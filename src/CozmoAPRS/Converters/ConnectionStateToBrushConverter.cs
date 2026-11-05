using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using CozmoAPRS.Models;

namespace CozmoAPRS.Converters;

public sealed class ConnectionStateToBrushConverter : IValueConverter
{
    public static readonly ConnectionStateToBrushConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var state = value as ConnectionState? ?? ConnectionState.Disconnected;
        return state switch
        {
            ConnectionState.Connected => new SolidColorBrush(Color.Parse("#22C55E")),
            ConnectionState.Connecting => new SolidColorBrush(Color.Parse("#EAB308")),
            _ => new SolidColorBrush(Color.Parse("#EF4444"))
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
