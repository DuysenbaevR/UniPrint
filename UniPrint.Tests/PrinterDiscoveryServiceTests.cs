using UniPrint.Application;
using UniPrint.Core;

namespace UniPrint.Tests;

public sealed class PrinterDiscoveryServiceTests
{
    [Fact]
    public async Task DiscoverAsyncReturnsRegisteredPrinters()
    {
        var expected = new PrinterInfo
        {
            PrinterName = "HP Test Printer",
            Manufacturer = "HP",
            Model = "HP Test Printer",
            PortName = "USB001",
            ConnectionType = "USB",
            DriverName = "HP Universal Printing PCL 6",
            DriverVersion = "61.0.1",
            Status = PrinterConnectionStatus.Connected,
            IsDefault = true,
            IsUsb = true,
            IsDriverInstalled = true
        };
        var discovery = new FakePrinterDiscovery(expected);
        var service = new PrinterDiscoveryService(discovery);

        var result = await service.DiscoverAsync();

        var printer = Assert.Single(result);
        Assert.True(printer.IsDefault);
        Assert.True(printer.IsUsb);
        Assert.True(printer.IsDriverInstalled);
        Assert.Equal("USB", printer.ConnectionType);
    }

    [Fact]
    public async Task DiscoverAsyncPreservesOfflineStatus()
    {
        var discovery = new FakePrinterDiscovery(new PrinterInfo
        {
            PrinterName = "Offline Printer",
            PortName = "WSD-Offline",
            ConnectionType = "WSD",
            Status = PrinterConnectionStatus.Offline,
            IsDriverInstalled = true
        });
        var service = new PrinterDiscoveryService(discovery);

        var result = await service.DiscoverAsync();

        Assert.Equal(PrinterConnectionStatus.Offline, Assert.Single(result).Status);
    }

    [Fact]
    public async Task DiscoverAsyncHonorsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var service = new PrinterDiscoveryService(new FakePrinterDiscovery());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DiscoverAsync(cancellation.Token));
    }

    private sealed class FakePrinterDiscovery(params PrinterInfo[] printers)
        : IPrinterDiscovery
    {
        public Task<IReadOnlyList<PrinterInfo>> DiscoverAsync(
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<PrinterInfo>>(printers);
        }
    }
}
