namespace Winqz.ViewModels;

/// <summary>A group filter chip on the Accounts tab ("" key = All).</summary>
public sealed record GroupChip(string Key, string Label, int Count, string? Color, bool IsOn)
{
    public bool HasColor => Color != null;
}
