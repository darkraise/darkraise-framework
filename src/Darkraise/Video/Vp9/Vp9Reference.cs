using Darkraise.Imaging.Codecs;

namespace Darkraise.Video.Vp9;

/// <summary>What the samples of a picture are.</summary>
/// <param name="Depth">How many bits a sample has.</param>
/// <param name="IsHalfWide">Whether the colours have a sample for every two pixels of a row.</param>
/// <param name="IsHalfHigh">Whether the colours have a row for every two of the pixels.</param>
internal readonly record struct Vp9Format(int Depth, bool IsHalfWide, bool IsHalfHigh);

/// <summary>A decoded picture, from which others can be made.</summary>
internal sealed record Vp9Reference(Picture<ushort> Picture, int Width, int Height, Vp9Format Format, CicpColour? Color);
