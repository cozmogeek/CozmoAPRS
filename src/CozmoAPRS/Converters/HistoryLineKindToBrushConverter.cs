using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using CozmoAPRS.Models;

namespace CozmoAPRS.Converters;

public sealed class HistoryLineKindToBrushConverter : IValueConverter
{
    public static readonly HistoryLineKindToBrushConverter Instance = new();

    private static readonly IBrush OwnSent = new SolidColorBrush(Color.Parse("#F87171"));      // red
    private static readonly IBrush Igated = new SolidColorBrush(Color.Parse("#4ADE80"));       // green
    private static readonly IBrush AprsIsError = new SolidColorBrush(Color.Parse("#FBBF24"));  // amber
    private static readonly IBrush AprsIsDebug = new SolidColorBrush(Color.Parse("#38BDF8"));  // sky
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#E5E5E5"));

    public static IBrush BrushFor(HistoryLineKind kind) => kind switch
    {
        HistoryLineKind.OwnSent => OwnSent,
        HistoryLineKind.Igated => Igated,
        HistoryLineKind.AprsIsError => AprsIsError,
        HistoryLineKind.AprsIsDebug => AprsIsDebug,
        _ => Normal
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BrushFor(value as HistoryLineKind? ?? HistoryLineKind.Normal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
