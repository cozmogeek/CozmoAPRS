namespace CozmoAPRS.Models.Settings;

public sealed class AppSettings
{
    public AprsSettings Aprs { get; set; } = new();
    public TncSettings Tnc { get; set; } = new();
    public AprsIsSettings AprsIs { get; set; } = new();
    public List<string> RecentCallsigns { get; set; } = [];
}
