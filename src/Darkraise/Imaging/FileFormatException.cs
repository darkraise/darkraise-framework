namespace Darkraise.Imaging;

public class FileFormatException : ImagingException
{
    public FileFormatException(string message, Exception? inner = null)
        : base(message, inner) { }
}

public sealed class MalformedFileException(string message, Exception? inner = null) : FileFormatException(message, inner);

// A declared size, frame count or buffered input passed a configured limit: the input may be well formed.
public sealed class ImageLimitExceededException(string message) : FileFormatException(message);

public sealed class UnsupportedFormatVersionException(int fileMinReader, int readerSupports)
    : FileFormatException($"File requires reader version {fileMinReader}; this build supports {readerSupports}.")
{
    public int FileMinReader { get; } = fileMinReader;
    public int ReaderSupports { get; } = readerSupports;
}

public sealed class DiskFullException(long freeBytes, long neededBytes)
    : FileFormatException($"Insufficient disk space: {freeBytes} free, {neededBytes} needed.");

public sealed class ReadOnlyDestinationException(string path)
    : FileFormatException($"Destination is read-only: {path}. Try Save As.");

public sealed class FileInUseException(string path) : FileFormatException($"File is in use by another process: {path}.");

public sealed class CodecUnavailableException(string message) : FileFormatException(message);

/// <summary>A codec threw something other than a file-format, I/O, cancellation or out-of-memory failure.</summary>
/// <param name="formatId">The id of the codec's format.</param>
/// <param name="inner">What the codec threw.</param>
public sealed class CodecFaultException(string formatId, Exception inner)
    : FileFormatException($"The '{formatId}' codec failed.", inner)
{
    /// <summary>The id of the failing codec's format.</summary>
    public string FormatId { get; } = formatId;
}

public sealed class RawDecodeException(string message, Exception? inner = null) : FileFormatException(message, inner);

// Probe matched no known container signature (doc 10 §Probe funnel): the extension is only a hint,
// so an unrecognized magic is a typed rejection, never a guess at the format.
public sealed class UnsupportedFormatException(string message) : FileFormatException(message);

// Place (FR-FILE-13) inserts one image as one placed layer, so a source the probe recognizes but cannot be
// reduced to a single image is rejected outright rather than partially imported.
public sealed class UnsupportedPlaceSourceException(string path, string reason)
    : FileFormatException($"'{path}' cannot be placed: {reason}.")
{
    public string Path { get; } = path;
}

// Probe identified a camera-raw source: raw files divert out of the layer-open path into doc 15's
// Develop entry (FR-FILE-09). The app-side OpenRouter is the single catcher (doc 16 seam S7).
public sealed class NeedsDevelopException(string path)
    : FileFormatException($"'{path}' is a camera-raw file and must be developed before editing.")
{
    public string Path { get; } = path;
}
