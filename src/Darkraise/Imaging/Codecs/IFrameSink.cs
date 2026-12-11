namespace Darkraise.Imaging.Codecs;

/// <summary>
/// Receives the frames of a multi-frame decode, one pixel sink per frame. Every row of frame i is written before
/// <see cref="BeginFrame"/> is called for frame i + 1 or the decode returns; after an exception the last frame begun may
/// be incomplete.
/// </summary>
public interface IFrameSink
{
    /// <summary>
    /// Starts frame <paramref name="index"/>. Returning null ends the decode: no further frame is composited or delivered.
    /// </summary>
    /// <param name="index">The frame's index in the image.</param>
    /// <param name="delay">How long the frame shows; zero for a still image.</param>
    /// <returns>The sink that receives the frame's header and rows, or null to stop.</returns>
    IPixelSink? BeginFrame(int index, TimeSpan delay);
}
