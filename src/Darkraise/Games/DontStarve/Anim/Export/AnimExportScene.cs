namespace Darkraise.Games.DontStarve.Anim.Export;

using Darkraise.Games.DontStarve.Anim.Render;

public sealed record AnimExportScene(
    IAnimSymbolSource Symbols,
    IReadOnlySet<uint> HiddenSymbols,
    IReadOnlySet<uint> HiddenLayers,
    ColourCube? Cube,
    Func<uint, string?> NameOf
);

/// <summary>With <paramref name="MaxDimension"/> set the export fits its longer edge to it and
/// <paramref name="Scale"/> is ignored.</summary>
public readonly record struct AnimExportSize(float Scale, int? MaxDimension);

public readonly record struct Bgr(byte B, byte G, byte R);
