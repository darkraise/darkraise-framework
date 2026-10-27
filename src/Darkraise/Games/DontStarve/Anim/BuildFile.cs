namespace Darkraise.Games.DontStarve.Anim;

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
}
