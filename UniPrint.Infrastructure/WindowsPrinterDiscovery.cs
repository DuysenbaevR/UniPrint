using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using UniPrint.Core;

namespace UniPrint.Infrastructure;

/// <summary>
/// Reads registered printers from Win32_Printer and correlates USB queues with Win32_PnPEntity.
/// </summary>
public sealed partial class WindowsPrinterDiscovery : IPrinterDiscovery
{
    private readonly ILogger<WindowsPrinterDiscovery> _logger;

    public WindowsPrinterDiscovery(ILogger<WindowsPrinterDiscovery> logger)
    {
        _logger = logger;
    }

    public async Task<IReadOnlyList<PrinterInfo>> DiscoverAsync(
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var printers = new List<PrinterInfo>();

            try
            {
                var usbDevices = ReadUsbPrinterDevices(cancellationToken);

                using var searcher = new ManagementObjectSearcher(
                    @"root\CIMV2",
                    "SELECT * FROM Win32_Printer");

                foreach (ManagementObject printer in searcher.Get())
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var name = ReadString(printer, "Name") ?? "Unknown printer";
                    var portName = ReadString(printer, "PortName");
                    var driverName = ReadString(printer, "DriverName");
                    var driverVersion = ReadString(printer, "DriverVersion");
                    var isUsb = IsUsbPort(portName) ||
                                usbDevices.Any(x => QueueMatchesUsbDevice(name, portName, x));

                    var matchedDevice = isUsb
                        ? usbDevices.FirstOrDefault(x => QueueMatchesUsbDevice(name, portName, x))
                        : null;

                    var manufacturer = matchedDevice?.Manufacturer ?? "Unknown";
                    var model = matchedDevice?.Model ?? name;
                    var deviceInstanceId = matchedDevice?.DeviceInstanceId;

                    if (manufacturer == "Unknown")
                    {
                        manufacturer = InferManufacturer(name);
                    }

                    if (model == "Unknown")
                    {
                        model = name;
                    }

                    printers.Add(new PrinterInfo
                    {
                        PrinterName = name,
                        Manufacturer = manufacturer,
                        Model = model,
                        PortName = portName,
                        ConnectionType = GetConnectionType(portName, isUsb),
                        DriverName = driverName,
                        DriverVersion = driverVersion,
                        Status = ReadStatus(printer),
                        IsDefault = ReadBool(printer, "Default"),
                        IsUsb = isUsb,
                        IsDriverInstalled = !string.IsNullOrWhiteSpace(driverName),
                        DeviceInstanceId = deviceInstanceId
                    });
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to discover printers from the Windows print spooler.");
            }

            return (IReadOnlyList<PrinterInfo>)printers
                .OrderByDescending(x => x.IsDefault)
                .ThenBy(x => x.PrinterName, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }, cancellationToken);
    }

    private static IReadOnlyList<UsbPrinterDevice> ReadUsbPrinterDevices(
        CancellationToken cancellationToken)
    {
        var devices = new List<UsbPrinterDevice>();

        using var searcher = new ManagementObjectSearcher(
            @"root\CIMV2",
            "SELECT * FROM Win32_PnPEntity");

        foreach (ManagementObject entity in searcher.Get())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var deviceInstanceId = ReadString(entity, "PNPDeviceID");
            if (string.IsNullOrWhiteSpace(deviceInstanceId) ||
                !deviceInstanceId.StartsWith("USB", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = ReadString(entity, "Name") ?? "Unknown USB printer";
            var manufacturer = ReadString(entity, "Manufacturer") ?? "Unknown";
            var hardwareIds = ReadStringArray(entity, "HardwareID");
            var compatibleIds = ReadStringArray(entity, "CompatibleID");
            var classGuid = ReadString(entity, "ClassGuid");
            var service = ReadString(entity, "Service");

            var isPrinter =
                string.Equals(classGuid, "{4d36e979-e325-11ce-bfc1-08002be10318}",
                    StringComparison.OrdinalIgnoreCase) ||
                service?.Contains("usbprint", StringComparison.OrdinalIgnoreCase) == true ||
                name.Contains("printer", StringComparison.OrdinalIgnoreCase);

            if (!isPrinter)
            {
                continue;
            }

            var (vendorId, productId) = ParseVidPid(deviceInstanceId, hardwareIds);
            devices.Add(new UsbPrinterDevice
            {
                DeviceInstanceId = deviceInstanceId,
                Name = name,
                Manufacturer = manufacturer,
                Model = name,
                VendorId = vendorId,
                ProductId = productId,
                HardwareIds = hardwareIds.Concat(compatibleIds).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                IsUsb = true,
                IsPrinterInterface = true,
                Status = PrinterConnectionStatus.Connected
            });
        }

        return devices;
    }

    private static bool QueueMatchesUsbDevice(
        string printerName,
        string? portName,
        UsbPrinterDevice device)
    {
        if (IsUsbPort(portName))
        {
            var nameMatches = printerName.Contains(device.Name, StringComparison.OrdinalIgnoreCase) ||
                              device.Name.Contains(printerName, StringComparison.OrdinalIgnoreCase);
            var manufacturerMatches = device.Manufacturer != "Unknown" &&
                                      printerName.Contains(device.Manufacturer, StringComparison.OrdinalIgnoreCase);

            return nameMatches || manufacturerMatches;
        }

        return false;
    }

    private static PrinterConnectionStatus ReadStatus(ManagementObject printer)
    {
        if (ReadBool(printer, "WorkOffline"))
        {
            return PrinterConnectionStatus.Offline;
        }

        var statusCode = ReadValue(printer, "PrinterStatus") switch
        {
            ushort value => value,
            uint value => (ushort)value,
            int value => (ushort)value,
            _ => (ushort)0
        };

        return statusCode switch
        {
            3 => PrinterConnectionStatus.Connected,
            7 or 8 or 9 or 10 or 11 or 12 => PrinterConnectionStatus.Offline,
            2 => PrinterConnectionStatus.Offline,
            0 => PrinterConnectionStatus.Unknown,
            _ => PrinterConnectionStatus.Unknown
        };
    }

    private static string GetConnectionType(string? portName, bool isUsb)
    {
        if (isUsb)
        {
            return "USB";
        }

        if (portName?.StartsWith("WSD-", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "WSD";
        }

        if (portName?.Contains("IP_", StringComparison.OrdinalIgnoreCase) == true ||
            portName?.Contains("TCP", StringComparison.OrdinalIgnoreCase) == true ||
            portName?.Contains("IPP", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "Network";
        }

        return "Local";
    }

    private static bool IsUsbPort(string? portName)
        => portName?.Contains("USB", StringComparison.OrdinalIgnoreCase) == true;

    private static string InferManufacturer(string name)
    {
        var manufacturers = new[]
        {
            "HP", "Canon", "Epson", "Brother", "Samsung", "Xerox",
            "Pantum", "Kyocera", "Ricoh", "Zebra"
        };

        return manufacturers.FirstOrDefault(x =>
            name.Contains(x, StringComparison.OrdinalIgnoreCase)) ?? "Unknown";
    }

    private static (string? VendorId, string? ProductId) ParseVidPid(
        string deviceInstanceId,
        IReadOnlyList<string> hardwareIds)
    {
        foreach (var value in new[] { deviceInstanceId }.Concat(hardwareIds))
        {
            var match = VidPidRegex().Match(value);
            if (match.Success)
            {
                return (match.Groups["vid"].Value.ToUpperInvariant(),
                        match.Groups["pid"].Value.ToUpperInvariant());
            }
        }

        return (null, null);
    }

    private static string? ReadString(ManagementObject entity, string propertyName)
    {
        try
        {
            return entity.Properties[propertyName]?.Value?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static object? ReadValue(ManagementObject entity, string propertyName)
    {
        try
        {
            return entity.Properties[propertyName]?.Value;
        }
        catch
        {
            return null;
        }
    }

    private static bool ReadBool(ManagementObject entity, string propertyName)
    {
        try
        {
            return entity.Properties[propertyName]?.Value is bool value && value;
        }
        catch
        {
            return false;
        }
    }

    private static IReadOnlyList<string> ReadStringArray(
        ManagementObject entity,
        string propertyName)
    {
        try
        {
            if (entity.Properties[propertyName]?.Value is string[] values)
            {
                return values;
            }

            if (entity.Properties[propertyName]?.Value is string value)
            {
                return new[] { value };
            }
        }
        catch
        {
        }

        return Array.Empty<string>();
    }

    [GeneratedRegex(@"VID_(?<vid>[0-9A-Fa-f]{4}).*PID_(?<pid>[0-9A-Fa-f]{4})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VidPidRegex();
}
