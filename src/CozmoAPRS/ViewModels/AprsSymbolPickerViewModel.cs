using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.ViewModels;

public sealed class AprsSymbolSelection
{
    public AprsSymbolSelection(char table, char code)
    {
        Table = table;
        Code = code;
    }

    public char Table { get; }
    public char Code { get; }
}

public sealed class AprsSymbolPickerItem
{
    public required char Table { get; init; }
    public required char Code { get; init; }
    public Bitmap? Icon { get; init; }
    public string ToolTip { get; init; } = string.Empty;
}

public sealed class AprsSymbolPickerViewModel
{
    public ObservableCollection<AprsSymbolPickerItem> PrimarySymbols { get; } = [];
    public ObservableCollection<AprsSymbolPickerItem> AlternateSymbols { get; } = [];

    /// <summary>0 = Primary (/), 1 = Alternate (\).</summary>
    public int SelectedTabIndex { get; set; }

    public AprsSymbolPickerViewModel(char initialTable, char initialCode)
    {
        SelectedTabIndex = initialTable == '\\' ? 1 : 0;
        BuildTable('/', PrimarySymbols);
        BuildTable('\\', AlternateSymbols);
        _ = initialCode; // reserved for future scroll-into-view / highlight
    }

    private static void BuildTable(char table, ObservableCollection<AprsSymbolPickerItem> target)
    {
        foreach (var code in AprsSymbolCatalog.AllSymbolCodes())
        {
            Bitmap? icon = null;
            try
            {
                icon = AprsSymbolCatalog.GetIcon(table, code, size: 24);
            }
            catch
            {
                // Headless / missing assets — still list the cell.
            }

            target.Add(new AprsSymbolPickerItem
            {
                Table = table,
                Code = code,
                Icon = icon,
                ToolTip = AprsSymbolCatalog.Describe(table, code)
            });
        }
    }
}
