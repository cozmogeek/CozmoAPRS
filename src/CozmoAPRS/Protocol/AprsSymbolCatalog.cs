using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace CozmoAPRS.Protocol;

/// <summary>
/// Practical APRS symbol names + small generated glyph icons (primary <c>/</c> and alternate <c>\</c> tables).
/// Icons are drawn procedurally so the app does not ship a large sprite sheet.
/// </summary>
public static class AprsSymbolCatalog
{
    private static readonly Dictionary<string, WriteableBitmap> IconCache = new(StringComparer.Ordinal);
    private static readonly object Gate = new();

    public static string Describe(char table, char code)
    {
        var key = NormalizeKey(table, code);
        if (Names.TryGetValue(key, out var name))
            return $"{key}  {name}";
        if (Names.TryGetValue("/" + code, out name) && table is '/' or '\\' or (>= '0' and <= '9') or (>= 'A' and <= 'Z'))
        {
            var side = table == '\\' ? "alt" : table is >= '0' and <= '9' or (>= 'A' and <= 'Z') ? $"overlay {table}" : "primary";
            return $"{table}{code}  {name} ({side})";
        }

        return $"{table}{code}";
    }

    public static WriteableBitmap GetIcon(char table, char code, int size = 32)
    {
        var key = $"{NormalizeKey(table, code)}@{size}";
        lock (Gate)
        {
            if (IconCache.TryGetValue(key, out var cached))
                return cached;
            var bmp = RenderIcon(table, code, size);
            IconCache[key] = bmp;
            return bmp;
        }
    }

    private static string NormalizeKey(char table, char code)
    {
        var t = table == '\\' ? '\\' : '/';
        // Overlay digits/letters still use primary glyph art keyed by symbol code.
        if (table is (>= '0' and <= '9') or (>= 'A' and <= 'Z'))
            t = '/';
        return $"{t}{code}";
    }

    private static WriteableBitmap RenderIcon(char table, char code, int size)
    {
        var bmp = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var (bg, fg) = ColorsFor(table, code);
        using (var fb = bmp.Lock())
        {
            unsafe
            {
                var ptr = (byte*)fb.Address;
                var stride = fb.RowBytes;
                for (var y = 0; y < size; y++)
                {
                    for (var x = 0; x < size; x++)
                    {
                        var on = IsGlyphPixel(table, code, x, y, size);
                        var c = on ? fg : bg;
                        var o = y * stride + x * 4;
                        ptr[o + 0] = c.B;
                        ptr[o + 1] = c.G;
                        ptr[o + 2] = c.R;
                        ptr[o + 3] = 255;
                    }
                }
            }
        }

        return bmp;
    }

    private static (Color bg, Color fg) ColorsFor(char table, char code)
    {
        var alt = table == '\\' || table is >= '0' and <= '9';
        return code switch
        {
            '>' or '<' or 'j' or 'k' or 'u' or 'v' => (Color.Parse(alt ? "#1E3A5F" : "#1D4ED8"), Colors.White),
            '-' or 'h' or 'H' => (Color.Parse("#365314"), Colors.White),
            's' or 'S' or 'y' or 'Y' => (Color.Parse("#0F766E"), Colors.White),
            '#' or '&' or 'r' or 'R' or 'n' => (Color.Parse("#7C2D12"), Colors.White),
            '_' or 'W' or 'w' => (Color.Parse("#1E3A8A"), Colors.White),
            'O' or '0' or '*' => (Color.Parse("#4C1D95"), Colors.White),
            'd' => (Color.Parse("#9A3412"), Colors.White),
            _ => (Color.Parse(alt ? "#334155" : "#1F2937"), Colors.White)
        };
    }

    private static bool IsGlyphPixel(char table, char code, int x, int y, int size)
    {
        var gx = x * 16 / size;
        var gy = y * 16 / size;

        // Power boat on alternate table uses ship hull art.
        if (table == '\\' && code is 's' or 'Y' or 'y')
        {
            return (gy is >= 9 and <= 11 && gx is >= 3 and <= 12) ||
                   (gx == 8 && gy is >= 3 and <= 9) ||
                   (gy == 4 && gx is >= 7 and <= 10);
        }

        return code switch
        {
            '>' or 'j' or 'k' or 'u' or 'v' =>
                (gy is >= 7 and <= 10 && gx is >= 3 and <= 12) ||
                (gy is 11 && gx is >= 4 and <= 6) ||
                (gy is 11 && gx is >= 9 and <= 11) ||
                (gy is 6 && gx is >= 5 and <= 11),

            '-' or 'H' or 'h' =>
                (gy is >= 8 and <= 12 && gx is >= 4 and <= 11) ||
                (gy is 7 && gx is >= 5 and <= 10) ||
                (gy is 6 && gx is >= 6 and <= 9) ||
                (gy is 5 && gx is >= 7 and <= 8),

            'S' or 's' =>
                Math.Abs(gx - 8) + Math.Abs(gy - 8) <= 3 ||
                (gy == 8 && gx is >= 2 and <= 14) ||
                (gx == 8 && gy is >= 3 and <= 13),

            '#' or '&' or 'r' or 'n' =>
                ((gx == 8 || gy == 8) && gx is >= 3 and <= 12 && gy is >= 3 and <= 12) ||
                (Math.Abs(gx - gy) <= 1 && gx is >= 4 and <= 11) ||
                (Math.Abs(gx + gy - 15) <= 1 && gx is >= 4 and <= 11),

            '[' or 'b' =>
                (Math.Abs(gx - 8) <= 1 && gy is >= 6 and <= 12) ||
                (Math.Abs(gx - 8) <= 2 && gy is >= 3 and <= 5) ||
                (gy == 7 && gx is >= 5 and <= 11),

            'O' or '0' or '*' or 'o' =>
                Dist2(gx, gy, 8, 8) is >= 9 and <= 16,

            'd' =>
                (gx == 8 && gy is >= 4 and <= 12) ||
                (gy is >= 5 and <= 10 && Math.Abs(gx - 8) <= (10 - gy) / 2 + 1),

            _ =>
                (gx is >= 4 and <= 11 && gy is >= 4 and <= 11 &&
                 !(gx is 4 or 11 && gy is 4 or 11)) ||
                (Math.Abs(gx - 8) <= 1 && Math.Abs(gy - 8) <= 1)
        };
    }

    private static int Dist2(int x, int y, int cx, int cy)
    {
        var dx = x - cx;
        var dy = y - cy;
        return dx * dx + dy * dy;
    }

    /// <summary>Common primary-table names (APRS 1.01 / aprs.fi community set, abbreviated).</summary>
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
        ["/D"] = "DX Cluster", // actually \D often; keep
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
