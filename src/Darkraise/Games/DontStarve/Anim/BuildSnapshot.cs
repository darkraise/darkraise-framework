namespace Darkraise.Games.DontStarve.Anim;

/// <summary>
/// A deep copy of a build's symbols, frames, vertices, atlas names and name table. Restoring replaces those with fresh
/// objects, so symbol and frame references taken before a restore are stale afterwards.
/// </summary>
public sealed class BuildSnapshot
{
    private readonly (uint NameHash, BuildSymbolFrame[] Frames)[] symbols;
    private readonly BuildVertex[] vertices;
    private readonly string[] atlasNames;
    private readonly KeyValuePair<uint, string>[] names;
    private readonly bool namesPresent;

    private BuildSnapshot(BuildFile build)
    {
        symbols = build.Symbols.Select(s => (s.NameHash, s.Frames.Select(Copy).ToArray())).ToArray();
        vertices = [.. build.Vertices];
        atlasNames = [.. build.AtlasNames];
        names = [.. build.Names.Entries];
        namesPresent = build.Names.Present;
    }

    public static BuildSnapshot Capture(BuildFile build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return new BuildSnapshot(build);
    }

    /// <summary>True when <paramref name="build"/> holds exactly what was captured: the same symbols in the same order,
    /// frames, vertices, atlas names and name table entries.</summary>
    public bool Matches(BuildFile build)
    {
        ArgumentNullException.ThrowIfNull(build);
        if (
            build.Symbols.Count != symbols.Length
            || build.Vertices.Count != vertices.Length
            || build.Names.Present != namesPresent
            || !build.AtlasNames.SequenceEqual(atlasNames, StringComparer.Ordinal)
            || !build.Names.Entries.SequenceEqual(names)
        )
            return false;
        for (int i = 0; i < vertices.Length; i++)
            if (!build.Vertices[i].Equals(vertices[i]))
                return false;
        for (int s = 0; s < symbols.Length; s++)
        {
            var (hash, frames) = symbols[s];
            var symbol = build.Symbols[s];
            if (symbol.NameHash != hash || symbol.Frames.Count != frames.Length)
                return false;
            for (int f = 0; f < frames.Length; f++)
                if (!SameFrame(symbol.Frames[f], frames[f]))
                    return false;
        }
        return true;
    }

    private static bool SameFrame(BuildSymbolFrame a, BuildSymbolFrame b) =>
        a.FrameNumber == b.FrameNumber
        && a.Duration == b.Duration
        && a.X.Equals(b.X)
        && a.Y.Equals(b.Y)
        && a.Width.Equals(b.Width)
        && a.Height.Equals(b.Height)
        && a.VertexStart == b.VertexStart
        && a.VertexCount == b.VertexCount;

    public void RestoreInto(BuildFile build)
    {
        ArgumentNullException.ThrowIfNull(build);
        build.Symbols.Clear();
        foreach (var (hash, frames) in symbols)
        {
            var symbol = new BuildSymbol { NameHash = hash };
            symbol.Frames.AddRange(frames.Select(Copy));
            build.Symbols.Add(symbol);
        }
        build.Vertices.Clear();
        build.Vertices.AddRange(vertices);
        build.AtlasNames.Clear();
        build.AtlasNames.AddRange(atlasNames);
        build.Names.Clear();
        foreach (var (hash, name) in names)
            build.Names.AddRaw(hash, name);
        build.Names.Present = namesPresent;
    }

    private static BuildSymbolFrame Copy(BuildSymbolFrame f) =>
        new()
        {
            FrameNumber = f.FrameNumber,
            Duration = f.Duration,
            X = f.X,
            Y = f.Y,
            Width = f.Width,
            Height = f.Height,
            VertexStart = f.VertexStart,
            VertexCount = f.VertexCount,
        };
}
