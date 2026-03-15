using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger.ServiceModels;

/// <summary>
/// Represents a difference in a single data item.
/// </summary>
public class ItemDiff
{
    public string Key { get; set; } = string.Empty;
    public DiffType DiffType { get; set; }
    public string OldValue { get; set; } = string.Empty;
    public string NewValue { get; set; } = string.Empty;
}
