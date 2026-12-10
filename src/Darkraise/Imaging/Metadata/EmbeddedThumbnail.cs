using Darkraise.IO;

namespace Darkraise.Imaging.Metadata;

/// <summary>A thumbnail or preview image a file carries, located but not loaded.</summary>
public sealed class EmbeddedThumbnail
{
    internal EmbeddedThumbnail(ThumbnailSource source, string formatId, int? width, int? height, long offset, long length)
    {
        Source = source;
        FormatId = formatId;
        Width = width;
        Height = height;
        Offset = offset;
        Length = length;
    }

    /// <summary>Where the file keeps the thumbnail.</summary>
    public ThumbnailSource Source { get; }

    /// <summary>The codec format id of the thumbnail's bytes, such as <c>jpeg</c>.</summary>
    public string FormatId { get; }

    /// <summary>The thumbnail's width in pixels, when the file states it.</summary>
    public int? Width { get; }

    /// <summary>The thumbnail's height in pixels, when the file states it.</summary>
    public int? Height { get; }

    /// <summary>
    /// The offset of the thumbnail's bytes in the source that was read; for <see cref="MetadataReader.Parse"/>, in the
    /// EXIF block.
    /// </summary>
    public long Offset { get; }

    /// <summary>The length of the thumbnail's bytes.</summary>
    public long Length { get; }

    /// <summary>Reads the thumbnail's bytes from the source they were located in.</summary>
    /// <param name="source">The source <see cref="MetadataReader.Read"/> read, or the EXIF block for a parsed set.</param>
    /// <returns>The thumbnail's bytes, as stored.</returns>
    /// <exception cref="MalformedFileException">The source ends before the thumbnail does.</exception>
    public byte[] ReadBytes(IByteSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (Offset < 0 || Length > source.Length - Offset || Length > int.MaxValue)
        {
            throw new MalformedFileException(
                $"The thumbnail at {Offset} takes {Length} bytes, past the end of the {source.Length}-byte source."
            );
        }

        byte[] bytes = new byte[Length];
        if (source.ReadAt(Offset, bytes) != bytes.Length)
        {
            throw new MalformedFileException($"The thumbnail at {Offset} could not be read whole.");
        }

        return bytes;
    }
}
