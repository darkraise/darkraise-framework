namespace Darkraise.Imaging.Codecs;

/// <summary>Receives decoded rows: <see cref="Begin"/> once, then <see cref="WriteRows"/>.</summary>
public interface IPixelSink
{
    /// <summary>Starts the image.</summary>
    /// <param name="header">The image's header.</param>
    void Begin(ImageHeader header);

    /// <summary>
    /// Receives <paramref name="rowCount"/> rows of one plane, <see cref="ImageHeader.Extent"/> wide, with
    /// <paramref name="y"/> counted from the extent's top. Each plane arrives top-down with no gaps.
    /// </summary>
    /// <param name="plane">The plane index.</param>
    /// <param name="y">The first row's index within the extent.</param>
    /// <param name="rowCount">The number of rows.</param>
    /// <param name="rows">The rows; valid only for the duration of the call.</param>
    /// <param name="stride">The byte distance between rows.</param>
    void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride);
}
