namespace UniPrint.Core;

/// <summary>Detects USB printer PnP devices and publishes plug/unplug changes.</summary>
public interface IUsbPrinterDetector : IAsyncDisposable, IDisposable
{
    event EventHandler<UsbPrinterChangedEventArgs>? PrinterChanged;

    Task<IReadOnlyList<UsbPrinterDevice>> ScanAsync(CancellationToken cancellationToken = default);
    Task StartWatchingAsync(CancellationToken cancellationToken = default);
    Task StopWatchingAsync(CancellationToken cancellationToken = default);
}
