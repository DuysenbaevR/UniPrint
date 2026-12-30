using UniPrint.Core;

namespace UniPrint.Application;

/// <summary>Application-level USB printer scan and change aggregation service.</summary>
public sealed class UsbPrinterService
{
    private readonly IUsbPrinterDetector _detector;
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    public UsbPrinterService(IUsbPrinterDetector detector)
    {
        _detector = detector;
        _detector.PrinterChanged += OnPrinterChanged;
    }

    public event EventHandler<UsbPrinterChangedEventArgs>? PrinterChanged;

    public async Task<IReadOnlyList<UsbPrinterDevice>> ScanAsync(CancellationToken cancellationToken = default)
    {
        await _scanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _detector.ScanAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _scanLock.Release();
        }
    }

    public Task StartWatchingAsync(CancellationToken cancellationToken = default)
        => _detector.StartWatchingAsync(cancellationToken);

    public Task StopWatchingAsync(CancellationToken cancellationToken = default)
        => _detector.StopWatchingAsync(cancellationToken);

    private void OnPrinterChanged(object? sender, UsbPrinterChangedEventArgs args)
        => PrinterChanged?.Invoke(this, args);
}
