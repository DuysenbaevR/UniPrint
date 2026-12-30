namespace UniPrint.Core;

/// <summary>Connection and readiness state for a discovered printer.</summary>
public enum PrinterConnectionStatus
{
    Unknown,
    Connected,
    Disconnected,
    Offline
}

/// <summary>Detailed printer discovered from the Windows print spooler.</summary>
public sealed record PrinterInfo
{
    public required string PrinterName { get; init; }
    public string Manufacturer { get; init; } = "Unknown";
    public string Model { get; init; } = "Unknown";
    public string? PortName { get; init; }
    public string ConnectionType { get; init; } = "Unknown";
    public string? DriverName { get; init; }
    public string? DriverVersion { get; init; }
    public PrinterConnectionStatus Status { get; init; } = PrinterConnectionStatus.Unknown;
    public bool IsDefault { get; init; }
    public bool IsUsb { get; init; }
    public bool IsDriverInstalled { get; init; }
    public string? DeviceInstanceId { get; init; }
}

/// <summary>Printer details discovered through Windows PnP and printer queue data.</summary>
public sealed record UsbPrinterDevice
{
    public required string DeviceInstanceId { get; init; }
    public required string Name { get; init; }
    public string Manufacturer { get; init; } = "Unknown";
    public string Model { get; init; } = "Unknown";
    public string? VendorId { get; init; }
    public string? ProductId { get; init; }
    public IReadOnlyList<string> HardwareIds { get; init; } = Array.Empty<string>();
    public string? QueueName { get; init; }
    public string? PortName { get; init; }
    public string? DriverName { get; init; }
    public string? DriverVersion { get; init; }
    public PrinterConnectionStatus Status { get; init; } = PrinterConnectionStatus.Connected;
    public bool IsUsb { get; init; } = true;
    public bool IsPrinterInterface { get; init; }
    public bool IsInWindowsPrinterQueue { get; init; }
}

public enum UsbPrinterChangeType
{
    Added,
    Removed,
    Refreshed
}

public sealed class UsbPrinterChangedEventArgs : EventArgs
{
    public UsbPrinterChangedEventArgs(UsbPrinterChangeType changeType, UsbPrinterDevice device)
    {
        ChangeType = changeType;
        Device = device;
    }

    public UsbPrinterChangeType ChangeType { get; }
    public UsbPrinterDevice Device { get; }
}
