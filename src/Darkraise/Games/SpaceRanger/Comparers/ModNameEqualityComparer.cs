using System.Diagnostics.CodeAnalysis;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Comparers;

/// <summary>
/// Compares mods by their module name.
/// </summary>
public class ModNameEqualityComparer : IEqualityComparer<Mod>
{
    public static ModNameEqualityComparer Instance { get; } = new();

    public bool Equals(Mod? x, Mod? y)
    {
        if (x?.ModuleInfo is null || y?.ModuleInfo is null)
            return false;
        return x.ModuleInfo.Name == y.ModuleInfo.Name;
    }

    public int GetHashCode([DisallowNull] Mod obj) =>
        obj.ModuleInfo?.Name.GetHashCode() ?? obj.RootPath.GetHashCode();
}
