using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs;

/// <summary>One frame to encode.</summary>
/// <param name="Buffer">The frame's pixels; the caller may reuse it once the encoder moves to the next frame.</param>
/// <param name="Delay">How long the frame shows in an animation.</param>
public sealed record EncodeFrame(PixelBuffer Buffer, TimeSpan Delay = default);
