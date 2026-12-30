using Darkraise.Imaging.Formats.Raw;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats;

internal enum DocumentKind
{
    Dfp,
    Psd,
    CameraRaw,
    Other,
}

// The formats a document opens from before any image codec is asked: the app's own DFP, PSD, and camera raw, most of
// which is TIFF, so the codec registry would call it TIFF.
internal static class DocumentFormatSniffer
{
    internal static DocumentKind Sniff(IByteSource source, string extension)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(extension);
        Span<byte> header = stackalloc byte[4];
        int read = source.ReadAt(0, header);
        header = header[..read];
        if (header.SequenceEqual("8BPS"u8))
            return DocumentKind.Psd;
        if (header.SequenceEqual((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]))
            return DocumentKind.Dfp;
        return RawSniffer.Identify(source, extension) == RawFileKind.None ? DocumentKind.Other : DocumentKind.CameraRaw;
    }
}
