namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

/// <summary>
/// Admission ceilings for <see cref="HaiSource"/>. Kept here rather than taken from the host app so the
/// framework does not depend on a consumer's limit type.
/// </summary>
public readonly record struct HaiLimits(long MaxPixelsPerFrame, long MaxPaletteBytes, int MaxFrames);
