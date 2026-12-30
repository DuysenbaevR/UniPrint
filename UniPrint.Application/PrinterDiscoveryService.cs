using UniPrint.Core;

namespace UniPrint.Application;

/// <summary>Application service for discovering Windows-registered printers.</summary>
public sealed class PrinterDiscoveryService
{
    private readonly IPrinterDiscovery _discovery;

    public PrinterDiscoveryService(IPrinterDiscovery discovery)
    {
        _discovery = discovery;
    }

    public Task<IReadOnlyList<PrinterInfo>> DiscoverAsync(
        CancellationToken cancellationToken = default)
        => _discovery.DiscoverAsync(cancellationToken);
}
