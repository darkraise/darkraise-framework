using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// A whole camera raw file in memory. A decoder that reads parts gets a source, and one that takes the whole file gets
/// <see cref="Bytes"/> without a copy.
/// </summary>
internal sealed class RawInput(ReadOnlyMemory<byte> bytes) : IByteSource
{
    private const int BytesPerRead = 1 << 20;

    private readonly IByteSource _source = ByteSource.FromMemory(bytes);

    public ReadOnlyMemory<byte> Bytes { get; } = bytes;

    public long Length => _source.Length;

    public int ReadAt(long offset, Span<byte> destination) => _source.ReadAt(offset, destination);

    public void Dispose() => _source.Dispose();

    /// <summary>The bytes of <paramref name="source"/>.</summary>
    /// <exception cref="ImageLimitExceededException">The file holds more than <see cref="DecodeLimits.MaxInputBytes"/>.</exception>
    /// <exception cref="RawDecodeException">The file ends before its length.</exception>
    public static ReadOnlyMemory<byte> ReadAll(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        long most = Math.Min(limits.MaxInputBytes, Array.MaxLength);
        if (source.Length > most)
            throw new ImageLimitExceededException($"The camera raw file is {source.Length} bytes; the limit is {most}.");
        if (source is RawInput held)
            return held.Bytes;

        byte[] file = CodecBuffers.Allocate((int)source.Length);
        for (int at = 0; at < file.Length; at += BytesPerRead)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<byte> part = file.AsSpan(at, Math.Min(BytesPerRead, file.Length - at));
            if (source.ReadAt(at, part) < part.Length)
                throw new RawDecodeException($"The camera raw file ends before its {file.Length} bytes.");
        }

        return file;
    }
}
