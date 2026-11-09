using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CozmoAPRS.Protocol;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class AprsConfigWindow : Window
{
    public AprsConfigWindow()
    {
        InitializeComponent();
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AprsConfigViewModel vm)
            return;

        // Explicit flush: binding can lag if OK is clicked while Callsign still has focus.
        vm.Callsign = CallsignBox.Text ?? string.Empty;

        if (vm.TryApply(out _))
            Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private async void OnPickSymbolClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not AprsConfigViewModel vm)
            return;

        var picker = new AprsSymbolPickerWindow(vm.CurrentSymbolTable, vm.CurrentSymbolCode);
        var selected = await picker.ShowDialog<AprsSymbolSelection?>(this);
        if (selected is null)
            return;

        vm.ApplyPickedSymbol(selected.Table, selected.Code);
    }

    private async void OnLocationDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not AprsConfigViewModel vm)
            return;

        var location = vm.Location?.Trim() ?? string.Empty;
        if (!AprsCoordinate.ContainsCoordinate(location))
            return;

        var call = vm.Callsign?.Trim();
        if (string.IsNullOrWhiteSpace(call) || !HistoryCallsign.TryNormalizeToken(call, out var normalized))
            return;

        // Prefer opening only when the caret/selection is on the coordinate token.
        var index = 0;
        if (sender is TextBox box)
        {
            index = box.SelectionStart;
            if (box.SelectionEnd > box.SelectionStart)
                index = (box.SelectionStart + box.SelectionEnd) / 2;
            else if (box.CaretIndex >= 0)
                index = box.CaretIndex;
        }

        if (!AprsCoordinate.TryGetAt(location, index, out _) &&
            !AprsCoordinate.TryGetAt(location, Math.Max(0, location.Length / 2), out _))
            return;

        e.Handled = true;
        await AprsFiBrowser.OpenAsync(this, HistoryCallsign.BuildAprsFiMapUrl(normalized));
    }
}
