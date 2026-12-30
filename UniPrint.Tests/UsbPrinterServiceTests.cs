using UniPrint.Application;
using UniPrint.Core;

namespace UniPrint.Tests;

public sealed class UsbPrinterServiceTests
{
    [Fact]
    public async Task ScanAsyncReturnsPrinterDevicesWithoutDuplicates()
    {
        var device = CreatePrinter("USB\\VID_03F0&PID_0617");
        var detector = new FakeUsbPrinterDetector(device, device);

        var service = new UsbPrinterService(detector);
        var result = await service.ScanAsync();

        Assert.Single(result);
        Assert.Equal("03F0", result[0].VendorId);
        Assert.Equal("0617", result[0].ProductId);
    }

    [Fact]
    public async Task PrinterChangedEventIsForwarded()
    {
        var detector = new FakeUsbPrinterDetector();
        var service = new UsbPrinterService(detector);
        var device = CreatePrinter("USB\\VID_04F9&PID_0063");
        UsbPrinterChangedEventArgs? received = null;
        service.PrinterChanged += (_, args) => received = args;

        detector.RaiseChanged(
            UsbPrinterChangeType.Added,
            device);

        Assert.NotNull(received);
        Assert.Equal(UsbPrinterChangeType.Added, received.ChangeType);
        Assert.Equal("USB\\VID_04F9&PID_0063", received.Device.DeviceInstanceId);
    }

    [Fact]
    public async Task CancellationDoesNotLeaveScanStateLocked()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var detector = new FakeUsbPrinterDetector();
        var service = new UsbPrinterService(detector);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ScanAsync(cancellation.Token));
    }

    private static UsbPrinterDevice CreatePrinter(string deviceInstanceId)
    {
        var vid = deviceInstanceId.Contains("VID_", StringComparison.OrdinalIgnoreCase)
            ? deviceInstanceId.Split("VID_", 2)[1].Split('&')[0]
            : null;
        var pid = deviceInstanceId.Contains("PID_", StringComparison.OrdinalIgnoreCase)
            ? deviceInstanceId.Split("PID_", 2)[1].Split('&')[0]
            : null;

        return new UsbPrinterDevice
        {
            DeviceInstanceId = deviceInstanceId,
            Name = "Test Printer",
            Manufacturer = "Test Manufacturer",
            Model = "Test Model",
            VendorId = vid,
            ProductId = pid,
            HardwareIds = new[] { deviceInstanceId },
            IsPrinterInterface = true,
            IsInWindowsPrinterQueue = false
        };
    }

    private sealed class FakeUsbPrinterDetector(params UsbPrinterDevice[] devices)
        : IUsbPrinterDetector
    {
        private readonly IReadOnlyList<UsbPrinterDevice> _devices =
            devices.DistinctBy(x => x.DeviceInstanceId, StringComparer.OrdinalIgnoreCase).ToArray();

        public event EventHandler<UsbPrinterChangedEventArgs>? PrinterChanged;

        public Task<IReadOnlyList<UsbPrinterDevice>> ScanAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_devices);
        }

        public Task StartWatchingAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task StopWatchingAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public void RaiseChanged(UsbPrinterChangeType type, UsbPrinterDevice device)
            => PrinterChanged?.Invoke(this, new UsbPrinterChangedEventArgs(type, device));

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
