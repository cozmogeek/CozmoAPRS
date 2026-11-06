using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace CozmoAPRS.Converters;

/// <summary>RX stoplight: green while lit, grey when idle.</summary>
public sealed class BoolToRxBrushConverter : IValueConverter
{
    public static readonly BoolToRxBrushConverter Instance = new();

    private static readonly IBrush Lit = new SolidColorBrush(Color.Parse("#22C55E"));
    private static readonly IBrush Idle = new SolidColorBrush(Color.Parse("#6B7280"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Lit : Idle;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
