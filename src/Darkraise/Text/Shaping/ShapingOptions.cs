using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

/// <summary>How <see cref="TextShaper.Shape"/> shapes a run.</summary>
public sealed record ShapingOptions
{
    /// <summary>The options a run is shaped with when given none: everything found from the text.</summary>
    public static ShapingOptions Default { get; } = new();

    /// <summary>The direction, or null for the script's horizontal direction (left to right when it has none).</summary>
    public ShapingDirection? Direction { get; init; }

    /// <summary>The script, or <see cref="UnicodeScript.None"/> for the first one the run's characters name.</summary>
    public UnicodeScript Script { get; init; }

    /// <summary>
    /// The language as a BCP 47 tag, such as <c>ur</c> or <c>zh-Hant-HK</c>, at most 64 characters; null, or a tag no
    /// OpenType language system matches, uses the font's default language system.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>Features turned on, off or set, over the whole run or part of it, in addition to the defaults.</summary>
    public IReadOnlyList<FontFeature> Features { get; init; } = [];

    /// <summary>How glyphs are grouped into clusters.</summary>
    public ShapingClusterLevel ClusterLevel { get; init; }

    /// <summary>What the run is, and what to keep or produce.</summary>
    public ShapingFlags Flags { get; init; }
}
