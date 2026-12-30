namespace Darkraise.Imaging;

/// <summary>A file cannot be read or written; the derived types say why.</summary>
public class FileFormatException : ImagingException
{
    /// <summary>Makes the exception.</summary>
    /// <param name="message">What is wrong, for the user.</param>
    /// <param name="inner">What caused it, if anything did.</param>
    public FileFormatException(string message, Exception? inner = null)
        : base(message, inner) { }
}

/// <summary>The file is damaged, or is not what it says it is.</summary>
/// <param name="message">What is wrong, for the user.</param>
/// <param name="inner">What caused it, if anything did.</param>
public sealed class MalformedFileException(string message, Exception? inner = null) : FileFormatException(message, inner);

// A declared size, frame count or buffered input passed a configured limit: the input may be well formed.
/// <summary>
/// A size, a number of frames or an amount of input is over a limit of the caller. The file may be in order; a caller who
/// trusts it can raise the limit.
/// </summary>
/// <param name="message">Which limit was passed.</param>
public sealed class ImageLimitExceededException(string message) : FileFormatException(message);

/// <summary>The file was written for a newer version of its reader.</summary>
/// <param name="fileMinReader">The oldest version of the reader that can read the file.</param>
/// <param name="readerSupports">The version of this reader.</param>
public sealed class UnsupportedFormatVersionException(int fileMinReader, int readerSupports)
    : FileFormatException($"File requires reader version {fileMinReader}; this build supports {readerSupports}.")
{
    /// <summary>The oldest version of the reader that can read the file.</summary>
    public int FileMinReader { get; } = fileMinReader;

    /// <summary>The version of this reader.</summary>
    public int ReaderSupports { get; } = readerSupports;
}

/// <summary>The disk has too little room for the file.</summary>
/// <param name="freeBytes">The free bytes.</param>
/// <param name="neededBytes">The bytes the file needs.</param>
public sealed class DiskFullException(long freeBytes, long neededBytes)
    : FileFormatException($"Insufficient disk space: {freeBytes} free, {neededBytes} needed.");

/// <summary>The file to write is read-only.</summary>
/// <param name="path">The path of the file.</param>
public sealed class ReadOnlyDestinationException(string path)
    : FileFormatException($"Destination is read-only: {path}. Try Save As.");

/// <summary>Another process holds the file.</summary>
/// <param name="path">The path of the file.</param>
public sealed class FileInUseException(string path) : FileFormatException($"File is in use by another process: {path}.");

/// <summary>
/// No codec of the registry reads or writes the format, or the pixels have a form that the step cannot work with.
/// </summary>
/// <param name="message">What is missing.</param>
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

/// <summary>A camera raw file cannot be decoded.</summary>
/// <param name="message">What is wrong, for the user.</param>
/// <param name="inner">What caused it, if anything did.</param>
public sealed class RawDecodeException(string message, Exception? inner = null) : FileFormatException(message, inner);

// Probe matched no known container signature (doc 10 §Probe funnel): the extension is only a hint,
// so an unrecognized magic is a typed rejection, never a guess at the format.
/// <summary>The format of the file, or the form of it, is not supported.</summary>
/// <param name="message">What is not supported.</param>
public sealed class UnsupportedFormatException(string message) : FileFormatException(message);

// Place (FR-FILE-13) inserts one image as one placed layer, so a source the probe recognizes but cannot be
// reduced to a single image is rejected outright rather than partially imported.
/// <summary>The file is known, but cannot be placed as one layer.</summary>
/// <param name="path">The path of the file.</param>
/// <param name="reason">Why it cannot be placed.</param>
public sealed class UnsupportedPlaceSourceException(string path, string reason)
    : FileFormatException($"'{path}' cannot be placed: {reason}.")
{
    /// <summary>The path of the file.</summary>
    public string Path { get; } = path;
}

// Probe identified a camera-raw source: raw files divert out of the layer-open path into doc 15's
// Develop entry (FR-FILE-09). The app-side OpenRouter is the single catcher (doc 16 seam S7).
/// <summary>The file is a camera raw file, which is developed before it is edited.</summary>
/// <param name="path">The path of the file.</param>
public sealed class NeedsDevelopException(string path)
    : FileFormatException($"'{path}' is a camera-raw file and must be developed before editing.")
{
    /// <summary>The path of the file.</summary>
    public string Path { get; } = path;
}
