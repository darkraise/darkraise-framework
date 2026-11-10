using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>What is wrong with a slice, as the overlay flags it and the panel explains it.</summary>
[Flags]
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The name the slice panel and the atlas editor read it by; the rule's alternative would rename the contract."
)]
public enum SliceFlags
{
    None = 0,

    /// <summary>Some part of its bounds lies past the canvas rectangle.</summary>
    OutsideTexture = 1,

    /// <summary>Another slice has exactly this name (ordinal, case-sensitive).</summary>
    DuplicateName = 2,
}

/// <summary>The checks that mark a slice as suspect. They never block an edit; they only point at the slice.</summary>
public static class SliceChecks
{
    /// <summary>The flagged slices only: a slice with nothing to report has no entry.</summary>
    public static IReadOnlyDictionary<SliceId, SliceFlags> Flags(ImmutableArray<Slice> slices, SizeI canvas)
    {
        var flags = new Dictionary<SliceId, SliceFlags>();
        if (slices.IsDefaultOrEmpty)
            return flags;

        var perName = new Dictionary<string, int>(slices.Length, StringComparer.Ordinal);
        foreach (var slice in slices)
            perName[slice.Name] = perName.GetValueOrDefault(slice.Name) + 1;

        foreach (var slice in slices)
        {
            var found = SliceFlags.None;
            var bounds = slice.Bounds;
            if (bounds.X < 0 || bounds.Y < 0 || bounds.Right > canvas.Width || bounds.Bottom > canvas.Height)
                found |= SliceFlags.OutsideTexture;
            if (perName[slice.Name] > 1)
                found |= SliceFlags.DuplicateName;
            if (found != SliceFlags.None)
                flags[slice.Id] = found;
        }

        return flags;
    }

    /// <summary>The tooltip text for a slice's flags, one line per flag, or null when there is nothing to say.</summary>
    public static string? Describe(SliceFlags flags)
    {
        var lines = new List<string>(2);
        if (flags.HasFlag(SliceFlags.OutsideTexture))
            lines.Add("Outside the texture");
        if (flags.HasFlag(SliceFlags.DuplicateName))
            lines.Add("Another region has this name");
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }
}
