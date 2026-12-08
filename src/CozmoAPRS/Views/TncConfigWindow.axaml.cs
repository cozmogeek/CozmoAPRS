using Avalonia.Controls;
using Avalonia.Interactivity;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class TncConfigWindow : Window
{
    private TncConfigViewModel? _hookedVm;
    private ProgressDialogWindow? _bluetoothProgress;
    private Task? _bluetoothProgressDialogTask;

    public TncConfigWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_hookedVm is not null)
            _hookedVm.BluetoothScanProgressChanged -= OnBluetoothScanProgressChanged;

        _hookedVm = DataContext as TncConfigViewModel;
        if (_hookedVm is not null)
            _hookedVm.BluetoothScanProgressChanged += OnBluetoothScanProgressChanged;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (DataContext is TncConfigViewModel vm &&
            vm.IsBluetoothMode &&
            vm.BluetoothDevices.Count == 0 &&
            !vm.IsBluetoothScanning)
        {
            _ = vm.RefreshBluetoothDevicesCommand.ExecuteAsync(null);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_hookedVm is not null)
            _hookedVm.BluetoothScanProgressChanged -= OnBluetoothScanProgressChanged;
        _hookedVm = null;
        CloseBluetoothProgress();
    }

    private void OnBluetoothScanProgressChanged(object? sender, bool scanning)
    {
        if (scanning)
            ShowBluetoothProgress();
        else
            CloseBluetoothProgress();
    }

    private void ShowBluetoothProgress()
    {
        if (_bluetoothProgress is not null)
            return;

        var progress = new ProgressDialogWindow(
            "Searching Bluetooth",
            "Looking for paired and nearby TNCs. This can take several seconds.");
        _bluetoothProgress = progress;
        // ShowDialog blocks interaction with the owner until Close — do not await here.
        _bluetoothProgressDialogTask = progress.ShowDialog(this);
    }

    private void CloseBluetoothProgress()
    {
        var progress = _bluetoothProgress;
        _bluetoothProgress = null;
        if (progress is null)
            return;

        try { progress.Close(); } catch { /* ignore */ }
        _bluetoothProgressDialogTask = null;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TncConfigViewModel vm && vm.TryApply(out _))
            Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is TncConfigViewModel { IsBluetoothScanning: true })
            return;
        Close(false);
    }
}
