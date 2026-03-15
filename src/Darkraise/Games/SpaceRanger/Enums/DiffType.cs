namespace Darkraise.Games.SpaceRanger.Enums;

/// <summary>
/// Type of difference detected during mod comparison.
/// </summary>
public enum DiffType
{
    Unchanged = -1,
    Added = 1,
    Removed = 2,
    Modified = 3,
}
