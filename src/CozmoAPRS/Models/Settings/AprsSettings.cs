using System.Collections.ObjectModel;

namespace CozmoAPRS.Models.Settings;

public sealed class AprsSettings
{
    public string Callsign { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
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
