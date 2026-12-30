using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using UniPrint.Application;
using UniPrint.Core;

namespace UniPrint.App;

/// <summary>UI state and commands for the main UniPrint window.</summary>
public sealed class MainViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly UsbPrinterService _printerService;
    private readonly CancellationTokenSource _lifetime = new();
    private string _statusMessage = "Ready";
    private bool _isScanning;

    public MainViewModel(UsbPrinterService printerService)
    {
        _printerService = printerService;
        _printerService.PrinterChanged += OnPrinterChanged;

        ScanCommand = new RelayCommand(ScanAsync);
        RefreshCommand = new RelayCommand(ScanAsync);
    }

    public ObservableCollection<UsbPrinterDevice> Printers { get; } = new();
    public RelayCommand ScanCommand { get; }
    public RelayCommand RefreshCommand { get; }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (_isScanning != value)
            {
                _isScanning = value;
                OnPropertyChanged();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (_statusMessage != value)
            {
                _statusMessage = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task InitializeAsync()
    {
        await _printerService.StartWatchingAsync(_lifetime.Token);
        await ScanAsync();
    }

    private async Task ScanAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        StatusMessage = "Scanning connected USB printers...";

        try
        {
            var printers = await _printerService.ScanAsync(_lifetime.Token);
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                Printers.Clear();
                foreach (var printer in printers)
                {
                    Printers.Add(printer);
                }

                StatusMessage = printers.Count == 0
                    ? "No USB printers detected"
                    : $"{printers.Count} USB printer(s) detected";
            });
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Scan cancelled";
        }
        catch (Exception ex)
        {
            StatusMessage = "Scan failed";
            System.Diagnostics.Trace.TraceError(ex.ToString());
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void OnPrinterChanged(object? sender, UsbPrinterChangedEventArgs args)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(async () =>
        {
            await ScanAsync();
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public async ValueTask DisposeAsync()
    {
        _printerService.PrinterChanged -= OnPrinterChanged;
        await _printerService.StopWatchingAsync(CancellationToken.None);
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
