namespace CozmoAPRS.Models;

/// <summary>One labeled row in the center-panel structured packet detail.</summary>
public sealed class DetailField
{
    public required string Label { get; init; }
    public required string Value { get; init; }
}
