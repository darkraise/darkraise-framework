using System.Diagnostics.CodeAnalysis;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Comparers;

/// <summary>
/// Compares DatItem pairs by their path and name.
/// </summary>
public class DatPairPathEqualityComparer : IEqualityComparer<DatItem>
{
    public static DatPairPathEqualityComparer Instance { get; } = new();

    public bool Equals(DatItem? x, DatItem? y)
    {
        if (x?.Path is null || y?.Path is null)
            return false;

        // Compare the two fields separately. Joining them with " - " made ("a - b", "c") and
        // ("a", "b - c") collide, because both flatten to the same string.
        return x.Path == y.Path && x.Name == y.Name;
    }

    public int GetHashCode([DisallowNull] DatItem obj) => HashCode.Combine(obj.Path, obj.Name);
}
