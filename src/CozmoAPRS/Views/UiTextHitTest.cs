using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace CozmoAPRS.Views;

/// <summary>Map pointer position → character index for TextBlock hit-testing.</summary>
internal static class UiTextHitTest
{
    public static int GetCharacterIndexAt(TextBlock tb, Point point)
    {
        var text = tb.Text ?? string.Empty;
        if (text.Length == 0)
            return 0;

        var pad = tb.Padding;
        var x = point.X - pad.Left;
        var y = point.Y - pad.Top;
        if (x < 0)
            x = 0;
        if (y < 0)
            y = 0;

        var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
        var wrapping = tb.TextWrapping == TextWrapping.NoWrap ? TextWrapping.NoWrap : TextWrapping.Wrap;
        var maxWidth = wrapping == TextWrapping.NoWrap
            ? double.PositiveInfinity
            : Math.Max(16, tb.Bounds.Width - pad.Left - pad.Right);

        using var layout = new TextLayout(
            text,
            typeface,
            tb.FontSize,
            Brushes.Transparent,
            TextAlignment.Left,
            wrapping,
            TextTrimming.None,
            null,
            FlowDirection.LeftToRight,
            maxWidth);

        if (layout.TextLines.Count == 0)
            return 0;

        double yAccum = 0;
        for (var i = 0; i < layout.TextLines.Count; i++)
        {
            var line = layout.TextLines[i];
            var lineBottom = yAccum + Math.Max(line.Height, tb.FontSize);
            var last = i == layout.TextLines.Count - 1;
            if (y < lineBottom || last)
            {
                var hit = line.GetCharacterHitFromDistance(x);
                var index = hit.FirstCharacterIndex;
                if (hit.TrailingLength > 0)
                    index += hit.TrailingLength;
                return Math.Clamp(index, 0, Math.Max(0, text.Length - 1));
            }

            yAccum = lineBottom;
        }

        return Math.Max(0, text.Length - 1);
    }
}
