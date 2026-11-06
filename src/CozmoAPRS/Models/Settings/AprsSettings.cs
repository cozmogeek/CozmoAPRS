using System.Collections.ObjectModel;

namespace CozmoAPRS.Models.Settings;

public sealed class AprsSettings
{
    public string Callsign { get; set; } = string.Empty;

    /// <summary>APRS uncompressed GPS / position text used on beacon TX (e.g. 4903.50N/07201.75W-).</summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>Comment appended after the position on beacon TX.</summary>
    public string BeaconComment { get; set; } = "CozmoAPRS";

    public string SelectedPath { get; set; } = "ARISS,DP0SNX";
    public bool SendMessageAcknowledgements { get; set; } = true;
    public int RetryCount { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 15;

    public ObservableCollection<string> SavedPaths { get; set; } = new(DefaultPaths);

    public static IReadOnlyList<string> DefaultPaths { get; } =
    [
        "ARISS,DP0SNX",
        "WIDE1-1,WIDE2-2",
        "WIDE1-1",
        "APRSAT",
        "ARISS",
        "TCPIP"
    ];

    public bool CanTransmit => !string.IsNullOrWhiteSpace(Callsign);
}
