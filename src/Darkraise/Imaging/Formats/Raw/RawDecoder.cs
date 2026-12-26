using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// The engine's camera raw decoder: DNG 1.0 to 1.7.1 with samples of a colour filter array (Bayer, X-Trans and other patterns
/// of red, green and blue) or of one or three channels, in every compression the specification names, and the makers' own
/// formats: Canon CR2, CR3 and CRW, Nikon NEF and NRW, Sony ARW and SR2, Fujifilm RAF, Olympus and OM System ORF, Panasonic
/// and Leica RW2, RWL and RAW, Pentax PEF, Samsung SRW, GoPro GPR, Phase One IIQ, Hasselblad 3FR and FFF, Kodak KDC and DCR,
/// Leaf MOS, Minolta MRW, Epson ERF and Sigma X3F. A file is known by its content, never by its name. A form that is not
/// read, such as Nikon's High Efficiency, fails with a <see cref="RawDecodeException"/> that names it. The decoder holds no
/// state: one instance serves any number of decodes at once.
/// </summary>
/// <remarks>
/// The members that take a source read only the parts of the file they need and hold to the limits given; those that take a
/// span copy it and use <see cref="DecodeLimits.Default"/>. <see cref="DecodeLimits.MaxInputBytes"/> counts the bytes of
/// the segments or previews that are decoded, not the length of the file, and <see cref="DecodeLimits.MaxWidth"/>, <see cref="DecodeLimits.MaxHeight"/> and
/// <see cref="DecodeLimits.MaxPixels"/> hold for the stored picture with its hidden borders, not for the part of it that a
/// header reports; a SuperCCD's picture, which is larger once it is turned upright, has to hold to them too. A decode runs on
/// up to eight threads and gives the same pixels whatever their number.
/// </remarks>
public sealed class RawDecoder : IRawDecoder
{
    /// <inheritdoc/>
    /// <exception cref="RawDecodeException">The file is damaged, or of a kind this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
    public RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file)
    {
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        return ReadCameraColor(source, DecodeLimits.Default);
    }

    /// <summary>
    /// Writes linear camera-space <see cref="Pixels.PixelFormat.Bgra16"/> pixels, matrix and white balance unapplied, into
    /// <paramref name="sink"/>, and returns the camera's colour facts.
    /// </summary>
    /// <param name="file">The whole file.</param>
    /// <param name="sink">
    /// Receives the pixels; the header states the orientation, which is not applied. Its calls come in order and one at a
    /// time, but not always on the calling thread.
    /// </param>
    /// <param name="ct">Cancels the decode.</param>
    /// <exception cref="RawDecodeException">The file is damaged, or of a kind this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
    public RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct)
    {
        using IByteSource source = ByteSource.FromMemory(file.ToArray());
        return DecodeCameraSpace(source, DecodeLimits.Default, sink, ct);
    }

    /// <summary>The camera's colour facts, without decoding pixels.</summary>
    /// <param name="source">The file; it stays open.</param>
    /// <param name="limits">
    /// The limits to enforce, as the remarks of this type have them. No picture is made, so those on its size do not count
    /// where they are below the default ones.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="RawDecodeException">The file is damaged, or of a kind this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
    public RawCameraColor ReadCameraColor(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        DecodeLimits usual = DecodeLimits.Default;
        // The defaults keep the numbers a reader computes with in range.
        limits = limits with
        {
            MaxWidth = Math.Max(limits.MaxWidth, usual.MaxWidth),
            MaxHeight = Math.Max(limits.MaxHeight, usual.MaxHeight),
            MaxPixels = Math.Max(limits.MaxPixels, usual.MaxPixels),
        };
        return Read(source, limits, static (reader, source, context) => reader.ReadColor(source, context), cancellationToken);
    }

    /// <summary>
    /// Writes linear camera-space <see cref="Pixels.PixelFormat.Bgra16"/> pixels, matrix and white balance unapplied, into
    /// <paramref name="sink"/>, and returns the camera's colour facts. The picture is the part a viewer shows; black is 0,
    /// white 65535, alpha opaque.
    /// </summary>
    /// <param name="source">The file; it stays open.</param>
    /// <param name="limits">
    /// The limits to enforce, as the remarks of this type have them. Everything the decode holds at a time counts against
    /// <see cref="DecodeLimits.MaxDecompressedBytes"/>, for a mosaic at least the stored samples and one thread's working
    /// memory; it takes fewer threads before it refuses. Only the code tables of lossless JPEG data, at most 33 KB a thread,
    /// are left out.
    /// </param>
    /// <param name="sink">
    /// Receives the pixels; the header states the orientation, which is not applied. Its calls come in order and one at a
    /// time, but not always on the calling thread.
    /// </param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <exception cref="RawDecodeException">The file is damaged, or of a kind this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
    public RawCameraColor DecodeCameraSpace(
        IByteSource source,
        DecodeLimits limits,
        IPixelSink sink,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sink);
        var pixels = new CallerSink(sink);
        return Read(
            source,
            limits,
            (reader, source, context) => RawPipeline.Run(reader, source, pixels, context),
            cancellationToken,
            pixels
        );
    }

    /// <summary>
    /// Draws a preview the camera or a converter stored in the file, which is finished and in display colour, unlike the raw
    /// picture: the smallest that fills <paramref name="target"/> in one direction, or the largest when none does. It is never
    /// scaled. A preview that the file says is in Adobe RGB or ProPhoto RGB has a profile of that space in its header, unless
    /// its own stream holds one. Without a profile, a colour preview is to be taken as sRGB and a grey one as gamma 2.2.
    /// </summary>
    /// <param name="source">The file; it stays open.</param>
    /// <param name="limits">
    /// The limits to enforce, as the remarks of this type have them; a preview that passes them is left out while another does
    /// not. A damaged one gives way to the next too, but after four decodes that failed no other is tried.
    /// </param>
    /// <param name="target">The size the preview will be fitted into, before orientation.</param>
    /// <param name="sink">Receives the preview in the format it is stored in; the header states the orientation.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <returns>False, with nothing written to <paramref name="sink"/>, when the file has no preview that can be read.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A side of <paramref name="target"/> is below 1.</exception>
    /// <exception cref="RawDecodeException">The file is damaged, or of a kind this decoder does not read.</exception>
    /// <exception cref="ImageLimitExceededException">No preview could be drawn, and a limit kept one out.</exception>
    public bool DecodePreview(
        IByteSource source,
        DecodeLimits limits,
        SizeI target,
        IPixelSink sink,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (target.Width < 1 || target.Height < 1)
            throw new ArgumentOutOfRangeException(nameof(target), target, "The target's width and height must be at least 1.");

        var pixels = new CallerSink(sink);
        return Read(
            source,
            limits,
            (reader, source, context) =>
                RawPreviews.Draw(source, reader.ReadPreviews(source, context), target, pixels, limits, cancellationToken),
            cancellationToken,
            pixels
        );
    }

    // What the codecs and readers say of a bad file reaches the caller as one exception; what the sink throws, a full disk for
    // one, stays as it is.
    private static T Read<T>(
        IByteSource source,
        DecodeLimits limits,
        Func<IRawFormatReader, IByteSource, RawDecodeContext, T> read,
        CancellationToken cancellationToken,
        CallerSink? sink = null
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return read(RawFormats.Resolve(source), source, RawDecodeContext.Create(limits, cancellationToken));
        }
        catch (Exception exception)
            when (exception is MalformedFileException or UnsupportedFormatException && !ReferenceEquals(exception, sink?.Failure))
        {
            throw new RawDecodeException(exception.Message, exception);
        }
    }
}
