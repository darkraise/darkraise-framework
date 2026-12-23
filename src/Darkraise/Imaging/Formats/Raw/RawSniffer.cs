using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>Names a camera raw file by its content.</summary>
internal static class RawSniffer
{
    /// <summary>
    /// The kind of the file, or <see cref="RawFileKind.None"/>. Reads the header and at most one TIFF directory; never throws
    /// for a damaged file. <paramref name="extension"/> (with its dot, any case, or null) decides only between a plain TIFF
    /// and a raw one that has no signature of its own.
    /// </summary>
    public static RawFileKind Identify(IByteSource source, string? extension) => throw new NotImplementedException();
}
