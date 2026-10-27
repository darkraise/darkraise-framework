namespace Darkraise.Games.DontStarve.Anim;

[Flags]
public enum AnimFacing : byte
{
    None = 0,
    Right = 1,
    Up = 2,
    Left = 4,
    Down = 8,
    UpRight = 16,
    UpLeft = 32,
    DownRight = 64,
    DownLeft = 128,
}

public readonly record struct AnimElement(
    uint SymbolHash,
    uint SymbolFrame,
    uint LayerHash,
    float A,
    float B,
    float C,
    float D,
    float Tx,
    float Ty,
    float Z
);

public sealed class AnimFrame
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public List<uint> Events { get; } = [];
    public List<AnimElement> Elements { get; } = [];
}

public sealed class Animation
{
    public string Name { get; set; } = "";
    public AnimFacing Facing { get; set; }
    public uint BankHash { get; set; }
    public float FrameRate { get; set; }
    public List<AnimFrame> Frames { get; } = [];
}

/// <summary>A decoded anim.bin: animations in stored order plus the trailing hash-to-name table.</summary>
public sealed class AnimFile
{
    public uint Version { get; set; } = 4;
    public List<Animation> Animations { get; } = [];
    public KleiNameTable Names { get; } = new();

    /// <summary>Anything the reader tolerated, such as stored totals that disagree with the counted ones.</summary>
    public List<string> Diagnostics { get; } = [];
}
