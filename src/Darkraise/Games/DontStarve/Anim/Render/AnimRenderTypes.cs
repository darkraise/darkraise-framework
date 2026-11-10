namespace Darkraise.Games.DontStarve.Anim.Render;

using Darkraise.Games.DontStarve.Formats;

public interface IAtlasPages
{
    /// <summary>Premultiplied, top-down RGBA of atlas page <paramref name="index"/>, or null when it cannot be decoded.</summary>
    KtexLevel? Page(int index);
}

/// <summary><paramref name="Source"/> is the caller's token for where the symbol came from (shown by element picking).</summary>
public readonly record struct ResolvedSymbol(BuildFile Build, BuildSymbol Symbol, IAtlasPages Pages, object Source);

public interface IAnimSymbolSource
{
    ResolvedSymbol? Resolve(uint symbolHash);
}

public enum AnimMissKind
{
    SymbolAbsent,
    FrameUncovered,
    PageUndecodable,
}

public readonly record struct AnimMiss(int Element, uint SymbolHash, AnimMissKind Kind);

public readonly record struct Rgba(float R, float G, float B, float A);

public readonly record struct AnimBounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public AnimBounds Union(AnimBounds o) =>
        IsEmpty ? o
        : o.IsEmpty ? this
        : new(Math.Min(Left, o.Left), Math.Min(Top, o.Top), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));
}

public readonly record struct AnimBoundsF(float Left, float Top, float Right, float Bottom)
{
    public bool IsEmpty => Right <= Left || Bottom <= Top;
}

public sealed class AnimRenderInput
{
    public required Animation Animation { get; init; }
    public int Frame { get; init; }
    public required IAnimSymbolSource Symbols { get; init; }
    public float Scale { get; init; } = 1f;
    public IReadOnlySet<uint> HiddenSymbols { get; init; } = new HashSet<uint>();
    public IReadOnlySet<uint> HiddenLayers { get; init; } = new HashSet<uint>();
    public ColourCube? Cube { get; init; }
    public Rgba? Modulate { get; init; }
    public bool WantPick { get; init; }

    /// <summary>Row bands composed in parallel; the output is identical for any value.</summary>
    public int Bands { get; init; } = 1;

    /// <summary>A caller-owned accumulator reused across frames in place of one rented from the shared pool, which rounds
    /// each size up to a power of two and keeps what it was given.</summary>
    public AnimAccumulator? Accumulator { get; init; }
}

/// <summary>The working array of <see cref="AnimCompositor.Compose"/>: 16 bytes a pixel, grown to the largest frame it has
/// served and never shared between threads.</summary>
public sealed class AnimAccumulator
{
    private float[] _buffer = [];

    internal float[] For(int floats)
    {
        if (_buffer.Length < floats)
            _buffer = new float[floats];
        return _buffer;
    }
}

public sealed class AnimRender
{
    public static AnimRender Empty { get; } = new() { Bgra = [], Misses = [] };

    /// <summary>Premultiplied BGRA, top-down, stride Width * 4.</summary>
    public required byte[] Bgra { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>The pixel of model (0, 0).</summary>
    public int OriginX { get; init; }
    public int OriginY { get; init; }
    public int[]? Pick { get; init; }
    public required IReadOnlyList<AnimMiss> Misses { get; init; }
}
