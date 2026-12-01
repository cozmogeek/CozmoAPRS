using Avalonia.Controls.Documents;
using Avalonia.Media;
using CozmoAPRS.Converters;
using CozmoAPRS.Models;

namespace CozmoAPRS.Views;

/// <summary>
/// Builds colored <see cref="Inline"/> runs for the Log so one SelectableTextBlock
/// can span multi-line selection while keeping per-line foreground colors.
/// </summary>
public static class HistoryLogFormatter
{
    public static void RebuildInlines(InlineCollection inlines, IReadOnlyList<HistoryLineEntry> lines)
    {
        inlines.Clear();
        for (var i = 0; i < lines.Count; i++)
        {
            var entry = lines[i];
            var text = entry.Text ?? string.Empty;
            if (i < lines.Count - 1)
                text += "\n";

            inlines.Add(new Run(text)
            {
                Foreground = HistoryLineKindToBrushConverter.BrushFor(entry.Kind)
            });
        }
    }

    /// <summary>
    /// Extract the single logical log line that contains <paramref name="charIndex"/>
    /// within the joined Log document (newlines between entries).
    /// </summary>
    public static string GetLineAt(string? fullText, int charIndex)
    {
        if (string.IsNullOrEmpty(fullText))
            return string.Empty;

        if (charIndex < 0)
            charIndex = 0;
        if (charIndex >= fullText.Length)
            charIndex = fullText.Length - 1;

        // A caret on the newline belongs to the preceding line.
        if (fullText[charIndex] == '\n' && charIndex > 0)
            charIndex--;

        var start = fullText.LastIndexOf('\n', charIndex);
        start = start < 0 ? 0 : start + 1;
        var end = fullText.IndexOf('\n', charIndex);
        if (end < 0)
            end = fullText.Length;
        return fullText[start..end];
    }
}
