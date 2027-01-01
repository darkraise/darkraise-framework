using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>What every stage of one decode shares. Safe to read from several threads.</summary>
/// <param name="Limits">The caller's limits; a stage checks a declared size against them before it allocates.</param>
/// <param name="Workers">
/// The most threads a stage may use, at least 1. A stage's output never depends on it. The calling thread rents the buffers
/// of every worker before it starts them, so that the limits refuse first and a test can count what was asked for.
/// </param>
/// <param name="CancellationToken">Checked at least once per row, segment, tile or directory.</param>
internal sealed record RawDecodeContext(DecodeLimits Limits, int Workers, CancellationToken CancellationToken)
{
    public static RawDecodeContext Create(DecodeLimits limits, CancellationToken cancellationToken) =>
        new(limits, Math.Min(Environment.ProcessorCount, 8), cancellationToken);

    /// <summary>The bytes MaxDecompressedBytes leaves beside a frame; negative when it does not hold the frame.</summary>
    public long BytesBeside(RawFrame frame) => Limits.MaxDecompressedBytes - RawLinearizer.BufferBytes(frame);

    /// <summary>
    /// The threads that may fill a frame: <see cref="Workers"/>, or as many of them as the memory beside the frame feeds.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <param name="shared">The bytes the decode holds beside the frame, whatever the number of threads.</param>
    /// <param name="each">The bytes a thread holds, at least 1.</param>
    /// <param name="most">The most threads that have something to do, at least 1.</param>
    /// <exception cref="LimitExceededException">MaxDecompressedBytes does not hold the frame and one thread.</exception>
    public int WorkersBeside(RawFrame frame, long shared, long each, int most)
    {
        long free = BytesBeside(frame);
        if (shared + each > free)
        {
            throw new LimitExceededException(
                $"Decoding a raw picture of {frame.Width}x{frame.Height} takes {shared + each} bytes beside it; the limit leaves {Math.Max(free, 0)}."
            );
        }

        return (int)Math.Clamp((free - shared) / each, 1, Math.Min(Workers, most));
    }
}
