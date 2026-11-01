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
