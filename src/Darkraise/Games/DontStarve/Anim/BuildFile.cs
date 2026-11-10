namespace Darkraise.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public sealed class BuildSymbolFrame
{
    public uint FrameNumber { get; set; }
    public uint Duration { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public uint VertexStart { get; set; }
    public uint VertexCount { get; set; }
}

public sealed class BuildSymbol
{
    public uint NameHash { get; set; }
    public List<BuildSymbolFrame> Frames { get; } = [];
}

public readonly record struct BuildVertex(float X, float Y, float Z, float U, float V, float W);

/// <summary>A decoded build.bin: symbols with their frames, the shared vertex table and the trailing name table.</summary>
public sealed class BuildFile
{
    public uint Version { get; set; } = 6;
    public string Name { get; set; } = "";
    public List<string> AtlasNames { get; } = [];
    public List<BuildSymbol> Symbols { get; } = [];
    public List<BuildVertex> Vertices { get; } = [];
    public KleiNameTable Names { get; } = new();

    /// <summary>Anything the reader tolerated, such as a stored frame total that disagrees with the counted one.</summary>
    public List<string> Diagnostics { get; } = [];

    /// <summary>Lays out a build the way Klei's compiler does: symbols sorted by name hash; frames by number.</summary>
    public static BuildFile Compose(
        string name,
        IReadOnlyList<ComposeSymbol> symbols,
        IReadOnlyDictionary<string, PackImage> images,
        PackResult packed,
        IReadOnlyList<string> pageNames
    )
    {
        var build = new BuildFile { Name = name };
        build.AtlasNames.AddRange(pageNames);
        var placements = packed.Placements.ToDictionary(p => p.Name, StringComparer.Ordinal);
        foreach (var sym in symbols.OrderBy(s => KleiHash.Of(s.Name)))
        {
            var symbol = new BuildSymbol { NameHash = build.Names.Add(sym.Name) };
            foreach (var f in sym.Frames.OrderBy(f => f.FrameNumber))
            {
                var image = images[f.ImageName];
                var placement = placements[f.ImageName];
                var page = packed.Pages[placement.Page];
                var verts = BuildVertexBuilder.ForFrame(
                    image.Rgba,
                    image.Width,
                    image.Height,
                    f.X,
                    f.Y,
                    placement,
                    page.Width,
                    page.Height
                );
                symbol.Frames.Add(
                    new BuildSymbolFrame
                    {
                        FrameNumber = f.FrameNumber,
                        Duration = f.Duration,
                        X = f.X,
                        Y = f.Y,
                        Width = image.Width,
                        Height = image.Height,
                        VertexStart = (uint)build.Vertices.Count,
                        VertexCount = (uint)verts.Count,
                    }
                );
                build.Vertices.AddRange(verts);
            }
            build.Symbols.Add(symbol);
        }
        return build;
    }
}

public sealed record ComposeFrame(uint FrameNumber, uint Duration, float X, float Y, string ImageName);

public sealed record ComposeSymbol(string Name, IReadOnlyList<ComposeFrame> Frames);
