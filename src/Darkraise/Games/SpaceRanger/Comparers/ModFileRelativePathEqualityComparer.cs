using System.Diagnostics.CodeAnalysis;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Comparers;

/// <summary>
/// Compares mod files by their relative path.
/// </summary>
public class ModFileRelativePathEqualityComparer : IEqualityComparer<ModFile>
{
    public static ModFileRelativePathEqualityComparer Instance { get; } = new();

    public bool Equals(ModFile? x, ModFile? y)
    {
        if (x?.RelativePath is null || y?.RelativePath is null)
            return false;
        return string.Equals(x.RelativePath, y.RelativePath, StringComparison.OrdinalIgnoreCase);
    }

    public int GetHashCode([DisallowNull] ModFile obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.RelativePath);
}
