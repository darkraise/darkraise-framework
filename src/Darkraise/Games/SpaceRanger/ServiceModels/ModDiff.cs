using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.ServiceModels;

/// <summary>
/// Represents a difference between two versions of a mod.
/// </summary>
public class ModDiff
{
    public string Name { get; set; } = string.Empty;
    public Mod? OldMod { get; set; }
    public Mod? NewMod { get; set; }
    public DiffType DiffType { get; set; }
    public List<FileDiff> FileDiffs { get; set; } = [];
}
