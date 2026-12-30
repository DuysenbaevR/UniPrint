using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using UniPrint.Core;

namespace UniPrint.Infrastructure;

/// <summary>
/// Enumerates USB PnP entities with WMI and correlates printer PnP data with Win32_Printer queues.
/// </summary>
public sealed partial class UsbPrinterDetector : IUsbPrinterDetector
{
    private const string PrinterClassGuid = "{4d36e979-e325-11ce-bfc1-08002be10318}";
    private readonly ILogger<UsbPrinterDetector> _logger;
    private readonly object _watchLock = new();
    private readonly Dictionary<string, UsbPrinterDevice> _knownDevices = new(StringComparer.OrdinalIgnoreCase);
    private ManagementEventWatcher? _creationWatcher;
    private ManagementEventWatcher? _deletionWatcher;
    private bool _watching;
    private bool _disposed;

    public UsbPrinterDetector(ILogger<UsbPrinterDetector> logger)
    {
        _logger = logger;
    }

    public event EventHandler<UsbPrinterChangedEventArgs>? PrinterChanged;

    public async Task<IReadOnlyList<UsbPrinterDevice>> ScanAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var printers = new Dictionary<string, UsbPrinterDevice>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var queues = ReadPrinterQueues(cancellationToken);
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

                    var hardwareIds = ReadStringArray(entity, "HardwareID");
                    var compatibleIds = ReadStringArray(entity, "CompatibleID");
                    var name = ReadString(entity, "Name") ?? "Unknown USB printer";
                    var manufacturer = ReadString(entity, "Manufacturer") ?? "Unknown";
                    var classGuid = ReadString(entity, "ClassGuid");
                    var service = ReadString(entity, "Service");

                    var (vendorId, productId) = ParseVidPid(deviceInstanceId, hardwareIds);
                    var queue = FindMatchingQueue(name, manufacturer, portHint: deviceInstanceId, queues);
                    var hasPrinterClass = string.Equals(classGuid, PrinterClassGuid, StringComparison.OrdinalIgnoreCase);
                    var hasPrinterService = service?.Contains("usbprint", StringComparison.OrdinalIgnoreCase) == true;
                    var nameLooksLikePrinter = name.Contains("printer", StringComparison.OrdinalIgnoreCase) ||
                                               name.Contains("laser", StringComparison.OrdinalIgnoreCase) ||
                                               name.Contains("label", StringComparison.OrdinalIgnoreCase);
                    var isPrinterInterface = hasPrinterClass ||
                                             hasPrinterService ||
                                             nameLooksLikePrinter ||
                                             queue is not null;

                    if (!isPrinterInterface)
                    {
                        continue;
                    }

                    var model = name;
                    if (queue is not null)
                    {
                        model = !string.IsNullOrWhiteSpace(queue.Model) ? queue.Model : name;
                        manufacturer = !string.IsNullOrWhiteSpace(queue.Manufacturer)
                            ? queue.Manufacturer
                            : manufacturer;
                    }

                    var status = queue is not null
                        ? queue.Status
                        : PrinterConnectionStatus.Connected;

                    var printer = new UsbPrinterDevice
                    {
                        DeviceInstanceId = deviceInstanceId,
                        Name = queue?.QueueName ?? name,
                        Manufacturer = manufacturer,
                        Model = model,
                        VendorId = vendorId,
                        ProductId = productId,
                        HardwareIds = hardwareIds.Concat(compatibleIds).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        QueueName = queue?.QueueName,
                        PortName = queue?.PortName,
                        DriverName = queue?.DriverName,
                        DriverVersion = queue?.DriverVersion,
                        Status = status,
                        IsUsb = true,
                        IsPrinterInterface = true,
                        IsInWindowsPrinterQueue = queue is not null
                    };

                    printers[deviceInstanceId] = printer;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to scan USB PnP printer devices.");
            }

            lock (_watchLock)
            {
                _knownDevices.Clear();
                foreach (var printer in printers.Values)
                {
                    _knownDevices[printer.DeviceInstanceId] = printer;
                }
            }

            return (IReadOnlyList<UsbPrinterDevice>)printers.Values
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task StartWatchingAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_watchLock)
        {
            if (_watching)
            {
                return Task.CompletedTask;
            }

            try
            {
                var scope = new ManagementScope(@"\\.\root\CIMV2");
                scope.Connect();

                _creationWatcher = new ManagementEventWatcher(
                    scope,
                    new EventQuery("SELECT * FROM __InstanceCreationEvent WITHIN 1 WHERE TargetInstance ISA 'Win32_PnPEntity'"));
                _creationWatcher.EventArrived += OnDeviceChanged;
                _creationWatcher.Start();

                _deletionWatcher = new ManagementEventWatcher(
                    scope,
                    new EventQuery("SELECT * FROM __InstanceDeletionEvent WITHIN 1 WHERE TargetInstance ISA 'Win32_PnPEntity'"));
                _deletionWatcher.EventArrived += OnDeviceChanged;
                _deletionWatcher.Start();

                _watching = true;
                _logger.LogInformation("USB PnP printer change notifications started.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not start WMI USB PnP change notifications.");
            }
        }

        return Task.CompletedTask;
    }

    public Task StopWatchingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_watchLock)
        {
            StopWatchers();
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_watchLock)
        {
            StopWatchers();
            _disposed = true;
        }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private void OnDeviceChanged(object sender, EventArrivedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _ = ReconcileChangeAsync();
    }

    private async Task ReconcileChangeAsync()
    {
        try
        {
            Dictionary<string, UsbPrinterDevice> previous;
            lock (_watchLock)
            {
                previous = _knownDevices.ToDictionary(
                    x => x.Key,
                    x => x.Value,
                    StringComparer.OrdinalIgnoreCase);
            }

            var current = await ScanAsync().ConfigureAwait(false);
            var currentById = current.ToDictionary(x => x.DeviceInstanceId, StringComparer.OrdinalIgnoreCase);

            foreach (var removedDevice in previous.Values.Where(x => !currentById.ContainsKey(x.DeviceInstanceId)))
            {
                PrinterChanged?.Invoke(this, new UsbPrinterChangedEventArgs(
                    UsbPrinterChangeType.Removed,
                    removedDevice));
            }

            foreach (var printer in current)
            {
                PrinterChanged?.Invoke(this, new UsbPrinterChangedEventArgs(
                    previous.ContainsKey(printer.DeviceInstanceId)
                        ? UsbPrinterChangeType.Refreshed
                        : UsbPrinterChangeType.Added,
                    printer));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reconcile USB printer PnP change.");
        }
    }

    private void StopWatchers()
    {
        if (_creationWatcher is not null)
        {
            _creationWatcher.EventArrived -= OnDeviceChanged;
            _creationWatcher.Stop();
            _creationWatcher.Dispose();
            _creationWatcher = null;
        }

        if (_deletionWatcher is not null)
        {
            _deletionWatcher.EventArrived -= OnDeviceChanged;
            _deletionWatcher.Stop();
            _deletionWatcher.Dispose();
            _deletionWatcher = null;
        }

        _watching = false;
    }

    private static IReadOnlyList<PrinterQueueRecord> ReadPrinterQueues(CancellationToken cancellationToken)
    {
        var queues = new List<PrinterQueueRecord>();
        using var searcher = new ManagementObjectSearcher(
            @"root\CIMV2",
            "SELECT * FROM Win32_Printer");

        foreach (ManagementObject printer in searcher.Get())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = (ushort?)ReadValue(printer, "PrinterStatus") switch
            {
                3 => PrinterConnectionStatus.Connected,
                7 => PrinterConnectionStatus.Offline,
                2 or 8 or 9 or 10 or 11 or 12 => PrinterConnectionStatus.Offline,
                _ => PrinterConnectionStatus.Unknown
            };

            queues.Add(new PrinterQueueRecord(
                ReadString(printer, "Name") ?? "Unknown",
                ReadString(printer, "PortName"),
                ReadString(printer, "DriverName"),
                ReadString(printer, "DriverVersion"),
                ReadString(printer, "Comment"),
                status));
        }

        return queues;
    }

    private static PrinterQueueRecord? FindMatchingQueue(
        string name,
        string manufacturer,
        string portHint,
        IReadOnlyList<PrinterQueueRecord> queues)
    {
        foreach (var queue in queues)
        {
            var portIsUsb = queue.PortName?.Contains("USB", StringComparison.OrdinalIgnoreCase) == true;
            var nameMatches = queue.QueueName.Contains(name, StringComparison.OrdinalIgnoreCase);
            var modelMatches = name.Length >= 4 &&
                               queue.QueueName.Contains(name[..Math.Min(name.Length, 12)], StringComparison.OrdinalIgnoreCase);
            var manufacturerMatches = !string.IsNullOrWhiteSpace(manufacturer) &&
                                      queue.QueueName.Contains(manufacturer, StringComparison.OrdinalIgnoreCase);

            if (portIsUsb && (nameMatches || modelMatches || manufacturerMatches))
            {
                return queue;
            }
        }

        return null;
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

    private static IReadOnlyList<string> ReadStringArray(ManagementObject entity, string propertyName)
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

    private sealed record PrinterQueueRecord(
        string QueueName,
        string? PortName,
        string? DriverName,
        string? DriverVersion,
        string? Manufacturer,
        PrinterConnectionStatus Status)
    {
        public string Model { get; } = QueueName;
    }
}
