using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CozmoAPRS.ViewModels;

namespace CozmoAPRS.Views;

public partial class SendMessageWindow : Window
{
    public SendMessageWindow()
    {
        InitializeComponent();
    }

    private async void OnSendClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SendMessageViewModel vm)
            return;

        if (await vm.SendAsync())
            Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    /// <summary>Enter in the body field activates Send (same as the default Send button).</summary>
    private void OnBodyKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        OnSendClick(SendButton, new RoutedEventArgs());
    }

    private void OnInsertGridClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SendMessageViewModel { CanInsertGridSquare: true } vm)
            return;
        InsertSnippet(vm, vm.GridSquareButtonLabel);
    }

    private void OnInsert599Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SendMessageViewModel vm)
            InsertSnippet(vm, "599");
    }

    private void OnInsertQslClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SendMessageViewModel vm)
            InsertSnippet(vm, "QSL");
    }

    private void OnInsert73Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SendMessageViewModel vm)
            InsertSnippet(vm, "73");
    }

    private void InsertSnippet(SendMessageViewModel vm, string snippet)
    {
        var caret = BodyBox.CaretIndex;
        // Prefer selection start when text is selected — replace selection first.
        if (BodyBox.SelectionStart != BodyBox.SelectionEnd)
        {
            var start = Math.Min(BodyBox.SelectionStart, BodyBox.SelectionEnd);
            var end = Math.Max(BodyBox.SelectionStart, BodyBox.SelectionEnd);
            var text = vm.Body ?? string.Empty;
            if (start >= 0 && end <= text.Length && end > start)
            {
                vm.Body = text.Remove(start, end - start);
                caret = start;
            }
        }

        var newCaret = vm.InsertAtCaret(caret, snippet);
        BodyBox.Focus();
        BodyBox.CaretIndex = newCaret;
        BodyBox.SelectionStart = newCaret;
        BodyBox.SelectionEnd = newCaret;
    }
}
