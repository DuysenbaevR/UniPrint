namespace UniPrint.Core;

/// <summary>Discovers printers registered with the Windows print spooler.</summary>
public interface IPrinterDiscovery
{
    Task<IReadOnlyList<PrinterInfo>> DiscoverAsync(CancellationToken cancellationToken = default);
}
