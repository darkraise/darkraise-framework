using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// An immutable set of codecs, asked in resolution order: priority descending, then the order they were added. Safe to
/// share between threads.
/// </summary>
public sealed class CodecRegistry
{
    private readonly (IImageCodec Codec, int Priority)[] _entries;
    private readonly IImageCodec[] _codecs;

    internal CodecRegistry((IImageCodec Codec, int Priority)[] entries)
    {
        // OrderByDescending is a stable sort, so equal priorities keep their add order.
        _entries = [.. entries.OrderByDescending(entry => entry.Priority)];
        _codecs = Array.ConvertAll(_entries, entry => entry.Codec);
    }

    /// <summary>The codecs in resolution order.</summary>
    public IReadOnlyList<IImageCodec> Codecs => _codecs;

    /// <summary>A registry of the built-in PNG, BMP and GIF codecs at <see cref="CodecPriority.Default"/>.</summary>
    /// <returns>The registry.</returns>
    public static CodecRegistry CreateDefault() =>
        new CodecRegistryBuilder().Add(new PngCodec()).Add(new BmpCodec()).Add(new GifCodec()).Build();

    /// <summary>A builder holding this registry's codecs with their priorities, to add more to.</summary>
    /// <returns>The builder.</returns>
    public CodecRegistryBuilder ToBuilder()
    {
        var builder = new CodecRegistryBuilder();
        foreach (var (codec, priority) in _entries)
            builder.Add(codec, priority);
        return builder;
    }

    /// <summary>
    /// Names the format of <paramref name="source"/> from its content: every decoding codec's
    /// <see cref="IImageCodec.Sniff"/> in resolution order, then, when all of them missed and a hint is given, their
    /// <see cref="IImageCodec.SniffWithHint"/>. The hint never overrides a content match.
    /// </summary>
    /// <param name="source">The encoded image.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <returns>The matching codec's format, or null when no decoding codec recognises the source.</returns>
    public ImageFormatInfo? Detect(IByteSource source, string? extensionHint = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        int sniffLength = 0;
        foreach (var codec in _codecs)
            if ((codec.Capabilities & CodecCapabilities.Decode) != 0)
                sniffLength = Math.Max(sniffLength, codec.SniffLength);
        var buffer = new byte[(int)Math.Min(source.Length, sniffLength)];
        ReadOnlySpan<byte> header = buffer.AsSpan(0, source.ReadAt(0, buffer));

        foreach (var codec in _codecs)
            if ((codec.Capabilities & CodecCapabilities.Decode) != 0 && codec.Sniff(Prefix(header, codec)))
                return codec.Format;
        if (extensionHint is null)
            return null;
        string extension = extensionHint.ToLowerInvariant();
        foreach (var codec in _codecs)
            if ((codec.Capabilities & CodecCapabilities.Decode) != 0 && codec.SniffWithHint(Prefix(header, codec), extension))
                return codec.Format;
        return null;
    }

    /// <summary>The first codec in resolution order for <paramref name="formatId"/> that can do everything in <paramref name="needed"/>.</summary>
    /// <param name="formatId">The format id, compared ordinally.</param>
    /// <param name="needed">The capabilities the codec must have.</param>
    /// <returns>The codec, or null when none qualifies.</returns>
    public IImageCodec? Find(string formatId, CodecCapabilities needed)
    {
        ArgumentNullException.ThrowIfNull(formatId);
        foreach (var codec in _codecs)
            if (string.Equals(codec.Format.Id, formatId, StringComparison.Ordinal) && (codec.Capabilities & needed) == needed)
                return codec;
        return null;
    }

    private static ReadOnlySpan<byte> Prefix(ReadOnlySpan<byte> header, IImageCodec codec) =>
        header[..Math.Min(header.Length, codec.SniffLength)];
}
