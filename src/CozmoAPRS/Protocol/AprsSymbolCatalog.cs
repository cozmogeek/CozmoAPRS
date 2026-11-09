using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace CozmoAPRS.Protocol;

/// <summary>
/// APRS symbol names + icons from the hessu/aprs-symbols PNG sprite sheets
/// (primary <c>/</c> and secondary <c>\</c> tables). See
/// <c>Assets/aprs-symbols/NOTICE.txt</c> and <c>COPYRIGHT.md</c>.
/// </summary>
public static class AprsSymbolCatalog
{
    public const string SymbolsSourceUrl = "https://github.com/hessu/aprs-symbols/";
    public const string SymbolsAuthor = "Heikki Hannikainen, OH7LZB";

    private const int SheetColumns = 16;
    private const int SheetRows = 6;
    public const char FirstSymbolCode = '!';
    public const char LastSymbolCode = '~';
    private const char FirstCode = FirstSymbolCode;
    private const char LastCode = LastSymbolCode;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Bitmap> IconCache = new(StringComparer.Ordinal);

    private static Bitmap? _primary24;
    private static Bitmap? _primary48;
    private static Bitmap? _secondary24;
    private static Bitmap? _secondary48;
    private static Bitmap? _overlay24;
    private static Bitmap? _overlay48;
    private static bool _sheetsLoadAttempted;
    private static bool _sheetsAvailable;

    public static string Describe(char table, char code)
    {
        var key = NormalizeKey(table, code);
        if (Names.TryGetValue(key, out var name))
            return $"{key}  {name}";
        if (Names.TryGetValue("/" + code, out name) &&
            table is '/' or '\\' or (>= '0' and <= '9') or (>= 'A' and <= 'Z'))
        {
            var side = table == '\\'
                ? "alt"
                : table is (>= '0' and <= '9') or (>= 'A' and <= 'Z')
                    ? $"overlay {table}"
                    : "primary";
            return $"{table}{code}  {name} ({side})";
        }

        return $"{table}{code}";
    }

    /// <summary>All printable APRS symbol codes on the hessu 16×6 sheets (<c>!</c>…<c>~</c>).</summary>
    public static IEnumerable<char> AllSymbolCodes()
    {
        for (var c = FirstSymbolCode; c <= LastSymbolCode; c++)
            yield return c;
    }

    /// <summary>
    /// Crop the symbol cell from the hessu sprite sheet and scale to <paramref name="size"/>.
    /// Returns null when assets or the Avalonia imaging platform are unavailable.
    /// </summary>
    public static Bitmap? GetIcon(char table, char code, int size = 32)
    {
        if (code is < FirstCode or > LastCode)
            return null;

        size = Math.Clamp(size, 8, 128);
        var cacheKey = $"{table}{code}@{size}";
        lock (Gate)
        {
            if (IconCache.TryGetValue(cacheKey, out var cached))
                return cached;

            EnsureSheetsLoaded();
            if (!_sheetsAvailable)
                return null;

            try
            {
                var bmp = RenderFromSheet(table, code, size);
                if (bmp is not null)
                    IconCache[cacheKey] = bmp;
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }

    private static string NormalizeKey(char table, char code)
    {
        var t = table == '\\' ? '\\' : '/';
        if (table is (>= '0' and <= '9') or (>= 'A' and <= 'Z'))
            t = '/';
        return $"{t}{code}";
    }

    private static void EnsureSheetsLoaded()
    {
        if (_sheetsLoadAttempted)
            return;

        _sheetsLoadAttempted = true;
        try
        {
            _primary24 = LoadSheet("aprs-symbols-24-0.png");
            _primary48 = LoadSheet("aprs-symbols-24-0-2x.png");
            _secondary24 = LoadSheet("aprs-symbols-24-1.png");
            _secondary48 = LoadSheet("aprs-symbols-24-1-2x.png");
            _overlay24 = LoadSheet("aprs-symbols-24-2.png");
            _overlay48 = LoadSheet("aprs-symbols-24-2-2x.png");
            _sheetsAvailable = _primary24 is not null && _secondary24 is not null;
        }
        catch
        {
            _sheetsAvailable = false;
        }
    }

    private static Bitmap? LoadSheet(string fileName)
    {
        var uri = new Uri($"avares://CozmoAPRS/Assets/aprs-symbols/{fileName}");
        if (!AssetLoader.Exists(uri))
            return null;

        using var stream = AssetLoader.Open(uri);
        return new Bitmap(stream);
    }

    private static Bitmap? RenderFromSheet(char table, char code, int size)
    {
        var index = code - FirstCode;
        var col = index % SheetColumns;
        var row = index / SheetColumns;
        if (row < 0 || row >= SheetRows)
            return null;

        var useHiRes = size > 24;
        Bitmap? sheet;
        var isOverlayTable = table is (>= '0' and <= '9') or (>= 'A' and <= 'Z');

        if (table == '\\' || isOverlayTable)
            sheet = useHiRes ? _secondary48 ?? _secondary24 : _secondary24 ?? _secondary48;
        else
            sheet = useHiRes ? _primary48 ?? _primary24 : _primary24 ?? _primary48;

        if (sheet is null)
            return null;

        var cell = sheet.PixelSize.Width / SheetColumns;
        if (cell <= 0 || sheet.PixelSize.Height / SheetRows != cell)
            return null;

        var src = new PixelRect(col * cell, row * cell, cell, cell);
        var cropped = new CroppedBitmap(sheet, src);

        if (size == cell && !isOverlayTable)
            return Materialize(cropped, cell);

        var result = ScaleTo(cropped, size);

        // Overlay tables: stamp the overlay character from sheet 2 when available.
        if (isOverlayTable)
        {
            var overlaySheet = useHiRes ? _overlay48 ?? _overlay24 : _overlay24 ?? _overlay48;
            if (overlaySheet is not null)
            {
                var overlayCell = overlaySheet.PixelSize.Width / SheetColumns;
                var overlayIndex = table - FirstCode;
                if (overlayIndex >= 0 && overlayIndex / SheetColumns < SheetRows)
                {
                    var oCol = overlayIndex % SheetColumns;
                    var oRow = overlayIndex / SheetColumns;
                    var overlayCrop = new CroppedBitmap(
                        overlaySheet,
                        new PixelRect(oCol * overlayCell, oRow * overlayCell, overlayCell, overlayCell));
                    result = CompositeCentered(result, ScaleTo(overlayCrop, size));
                }
            }
        }

        return result;
    }

    private static Bitmap Materialize(CroppedBitmap cropped, int size)
    {
        var rt = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var ctx = rt.CreateDrawingContext())
        {
            ctx.DrawImage(cropped, new Rect(0, 0, size, size));
        }

        return rt;
    }

    private static Bitmap ScaleTo(IImage source, int size)
    {
        var rt = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var ctx = rt.CreateDrawingContext())
        {
            ctx.DrawImage(source, new Rect(0, 0, size, size));
        }

        return rt;
    }

    private static Bitmap CompositeCentered(Bitmap under, Bitmap over)
    {
        var size = under.PixelSize.Width;
        var rt = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var ctx = rt.CreateDrawingContext())
        {
            ctx.DrawImage(under, new Rect(0, 0, size, size));
            ctx.DrawImage(over, new Rect(0, 0, size, size));
        }

        return rt;
    }

    /// <summary>Common primary/secondary table names (abbreviated community set).</summary>
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["/-"] = "House",
        ["/."] = "X",
        ["//"] = "Red Dot",
        ["\\/"] = "Blue Dot",
        ["/0"] = "Circle (0)",
        ["/1"] = "Circle (1)",
        ["/2"] = "Circle (2)",
        ["/3"] = "Circle (3)",
        ["/4"] = "Circle (4)",
        ["/5"] = "Circle (5)",
        ["/6"] = "Circle (6)",
        ["/7"] = "Circle (7)",
        ["/8"] = "Circle (8)",
        ["/9"] = "Circle (9)",
        ["/>"] = "Car",
        ["/<"] = "Motorcycle",
        ["/^"] = "Large Aircraft",
        ["/a"] = "Ambulance",
        ["/b"] = "Bike",
        ["/c"] = "Incident",
        ["/d"] = "Fire Station",
        ["/e"] = "Horse",
        ["/f"] = "Tractor",
        ["/g"] = "Glider",
        ["/h"] = "Hospital",
        ["/i"] = "ICP",
        ["/j"] = "Jeep",
        ["/k"] = "Truck",
        ["/l"] = "Laptop",
        ["/m"] = "Mic-E Repeater",
        ["/n"] = "Node",
        ["/o"] = "EOC",
        ["/p"] = "Rover",
        ["/q"] = "Grid Square",
        ["/r"] = "Antenna",
        ["/s"] = "Ship",
        ["/t"] = "Truck Stop",
        ["/u"] = "Bus",
        ["/v"] = "Van",
        ["/w"] = "Water Station",
        ["/x"] = "X (crossed)",
        ["/y"] = "Yacht",
        ["/z"] = "Shelter",
        ["/A"] = "Box",
        ["/B"] = "BBS",
        ["/C"] = "Canoe",
        ["/D"] = "DX Cluster",
        ["/E"] = "Event",
        ["/F"] = "Farm",
        ["/G"] = "Gas Station",
        ["/H"] = "Hotel",
        ["/I"] = "TCP/IP",
        ["/K"] = "School",
        ["/L"] = "PC User",
        ["/M"] = "Mac",
        ["/N"] = "NTS Station",
        ["/O"] = "Balloon",
        ["/P"] = "Police",
        ["/R"] = "Rec Vehicle",
        ["/S"] = "Shuttle / Satellite",
        ["/T"] = "SSTV",
        ["/U"] = "Bus",
        ["/V"] = "ATV",
        ["/W"] = "WX Station",
        ["/X"] = "Helicopter",
        ["/Y"] = "Yacht",
        ["/Z"] = "WinAPRS",
        ["/["] = "Human",
        ["/]"] = "ATP",
        ["/_"] = "WX Station",
        ["/#"] = "Digi",
        ["/&"] = "HF Gateway",
        ["/*"] = "Snowmobile",
        ["/\\"] = "Triangle",
        ["\\#"] = "Digi (green)",
        ["\\&"] = "Black Diamond",
        ["\\-"] = "House (HF)",
        ["\\>"] = "Red Car",
        ["\\S"] = "Satellite",
        ["\\s"] = "Power Boat",
        ["\\^"] = "Aircraft",
        ["\\_"] = "WX Site",
        ["\\O"] = "Rocket",
        ["\\k"] = "SUV",
        ["\\u"] = "Truck",
        ["\\v"] = "Van",
        ["\\j"] = "Truck",
    };
}
