using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Cff;
using Darkraise.Text.Fonts.Sfnt;
using Darkraise.Text.Fonts.Type1;
using Darkraise.Text.Fonts.Woff;

namespace Darkraise.Text.Fonts;

/// <summary>
/// A loaded font: a TrueType or OpenType font, a TrueType or OpenType collection of several faces, a WOFF or WOFF2
/// font, a Type1 font (PFA, PFB or as PDF embeds it), or a CFF font that stands alone. It holds its own copy of the
/// data, unpacked, never changes and needs no disposal.
/// </summary>
public sealed class FontFile
{
    private const int FirstReadBytes = 81_920;

    private FontFile(FontFace[] faces, long bytes)
    {
        Faces = Array.AsReadOnly(faces);
        Bytes = bytes;
    }

    // What the load took for the file and what it unpacked of it.
    internal long Bytes { get; }

    /// <summary>The faces: one, or a collection's members in order.</summary>
    public IReadOnlyList<FontFace> Faces { get; }

    /// <summary>Loads a font from memory. The bytes are copied, so the caller may reuse them afterwards.</summary>
    /// <param name="data">The font file.</param>
    /// <param name="options">How to load it, or null for the defaults.</param>
    /// <param name="cancellationToken">Stops the load.</param>
    /// <returns>The font.</returns>
    /// <exception cref="MalformedFileException">The font is damaged beyond use.</exception>
    /// <exception cref="UnsupportedFormatException">The data is not a font this module reads.</exception>
    /// <exception cref="ImageLimitExceededException">The font passes one of <see cref="FontLoadOptions.Limits"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static FontFile Load(
        ReadOnlyMemory<byte> data,
        FontLoadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        options ??= new FontLoadOptions();
        cancellationToken.ThrowIfCancellationRequested();
        CheckLength(data.Length, options.Limits);
        byte[] owned = AllocationHook.Allocate<byte>(data.Length);
        data.CopyTo(owned);
        return Parse(owned, options, cancellationToken);
    }

    /// <summary>Loads a font from a stream, from its current position to its end. The stream stays open.</summary>
    /// <param name="stream">The font file.</param>
    /// <param name="options">How to load it, or null for the defaults.</param>
    /// <param name="cancellationToken">Stops the load.</param>
    /// <returns>The font.</returns>
    /// <exception cref="MalformedFileException">The font is damaged beyond use.</exception>
    /// <exception cref="UnsupportedFormatException">The data is not a font this module reads.</exception>
    /// <exception cref="ImageLimitExceededException">The font passes one of <see cref="FontLoadOptions.Limits"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<FontFile> ReadAsync(
        Stream stream,
        FontLoadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new FontLoadOptions();
        ReadOnlyMemory<byte> owned = await ReadToEndAsync(stream, options.Limits, cancellationToken).ConfigureAwait(false);
        return Parse(owned, options, cancellationToken);
    }

    /// <summary>
    /// Reads what each face of a font says about itself, its format, names, style and variation axes, without loading
    /// the font: only the table directory, the <c>name</c>, <c>OS/2</c> and <c>fvar</c> tables and the headers of
    /// <c>head</c> and <c>post</c> are read. Of a WOFF font only those tables are unpacked, and a WOFF2 font is
    /// unpacked as far as the last of them. A Type1 font and a CFF font that stands alone have no tables and are read
    /// whole.
    /// </summary>
    /// <param name="source">The font file.</param>
    /// <param name="options">How to read it, or null for the defaults.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>One description per face, in order.</returns>
    /// <exception cref="MalformedFileException">The font is damaged beyond use.</exception>
    /// <exception cref="UnsupportedFormatException">The data is not a font this module reads.</exception>
    /// <exception cref="ImageLimitExceededException">The font passes one of <see cref="FontLoadOptions.Limits"/>.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public static Task<IReadOnlyList<FontInfo>> ReadInfoAsync(
        IByteSource source,
        FontLoadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        return Task.Run(() => ReadInfo(source, options ?? new FontLoadOptions(), cancellationToken), cancellationToken);
    }

    internal static IReadOnlyList<FontInfo> ReadInfo(
        IByteSource source,
        FontLoadOptions options,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckLength(source.Length, options.Limits);
        var bytes = new SourceFontBytes(source, options.Limits.MaxFileBytes, cancellationToken);
        var context = new LoadContext(options.Limits, cancellationToken);
        if (options.Format == FontFormat.Cff)
        {
            PostScriptDescription cff = CffFace.Describe(bytes.Read(0, bytes.Length, "CFF font"), context);
            return Array.AsReadOnly([new FontInfo(FontFormat.Cff, cff.Names, cff.Style, [], [])]);
        }

        ReadOnlySpan<byte> start = ReadStart(source, cancellationToken).Span;
        if (Type1Data.IsType1(start))
        {
            PostScriptDescription type1 = Type1Face.Describe(bytes.Read(0, bytes.Length, "Type1 font"), context);
            return Array.AsReadOnly([new FontInfo(FontFormat.Type1, type1.Names, type1.Style, [], [])]);
        }

        SfntDirectory[] directories =
            WoffFile.IsWoff(start) ? [WoffFile.Open(bytes, context)]
            : Woff2File.IsWoff2(start) ? Woff2File.Open(bytes, context)
            : SfntDirectory.ReadAll(bytes, options.Limits, cancellationToken);
        var faces = new FontInfo[directories.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var warnings = new List<FontWarning>();
            var description = SfntDescription.Read(directories[i], context, warnings);
            faces[i] = new FontInfo(
                description.Format,
                description.Names,
                description.Style,
                description.Variations?.Axes ?? [],
                warnings.AsReadOnly()
            );
        }

        return Array.AsReadOnly(faces);
    }

    private static FontFile Parse(ReadOnlyMemory<byte> owned, FontLoadOptions options, CancellationToken cancellationToken)
    {
        var context = new LoadContext(options.Limits, cancellationToken);
        if (options.Format == FontFormat.Cff)
        {
            return new FontFile([new FontFace(CffFace.Load(owned, context), [])], owned.Length + context.Unpacked);
        }

        if (Type1Data.IsType1(owned.Span))
        {
            return new FontFile([new FontFace(Type1Face.Load(owned, context), [])], owned.Length + context.Unpacked);
        }

        var bytes = new MemoryFontBytes(owned);
        SfntDirectory[] directories =
            WoffFile.IsWoff(owned.Span) ? [WoffFile.Load(bytes, context)]
            : Woff2File.IsWoff2(owned.Span) ? Woff2File.Load(bytes, context)
            : SfntDirectory.ReadAll(bytes, options.Limits, cancellationToken);
        var faces = new FontFace[directories.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var warnings = new List<FontWarning>();
            var sfnt = SfntFace.Load(directories[i], context, warnings);
            faces[i] = new FontFace(sfnt, warnings.AsReadOnly());
        }

        return new FontFile(faces, owned.Length + context.Unpacked);
    }

    // The first bytes are read apart from the font, so that a font as long as the cap is still read whole.
    private static ReadOnlyMemory<byte> ReadStart(IByteSource source, CancellationToken cancellationToken)
    {
        int length = (int)Math.Min(source.Length, Type1Data.SignatureBytes);
        var bytes = new SourceFontBytes(source, Type1Data.SignatureBytes, cancellationToken);
        return bytes.Read(0, length, "signature");
    }

    private static void CheckLength(long length, FontLimits limits)
    {
        if (length > limits.MaxFileBytes)
        {
            throw new ImageLimitExceededException($"The font has {length} bytes; the limit is {limits.MaxFileBytes}.");
        }
    }

    private static async Task<ReadOnlyMemory<byte>> ReadToEndAsync(
        Stream stream,
        FontLimits limits,
        CancellationToken cancellationToken
    )
    {
        int limit = limits.MaxFileBytes;
        long expected = Math.Min(FirstReadBytes, limit);
        if (stream.CanSeek)
        {
            expected = Math.Max(0, stream.Length - stream.Position);
            CheckLength(expected, limits);
        }

        byte[] buffer = AllocationHook.Allocate<byte>(expected);
        int total = 0;
        while (true)
        {
            total += await stream
                .ReadAtLeastAsync(buffer.AsMemory(total), buffer.Length - total, throwOnEndOfStream: false, cancellationToken)
                .ConfigureAwait(false);
            if (stream.CanSeek)
            {
                return buffer.AsMemory(0, total);
            }

            if (total < buffer.Length)
            {
                // The font keeps this memory for its life, so the room left from growing is given back.
                return buffer.AsSpan(0, total).ToArray();
            }

            if (total == limit)
            {
                CheckLength(total + (long)await stream.ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false), limits);
                return buffer;
            }

            byte[] larger = AllocationHook.Allocate<byte>(Math.Min(2L * buffer.Length, limit));
            buffer.CopyTo(larger, 0);
            buffer = larger;
        }
    }
}
