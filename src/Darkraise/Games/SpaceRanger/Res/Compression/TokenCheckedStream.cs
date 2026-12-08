using System.IO.Compression;
using Darkraise.Helpers;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Games.SpaceRanger.Res.Compression;

internal sealed class TokenCheckedStream(Stream inner, CancellationToken cancellationToken) : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    // The declared size comes from an untrusted header: more than an array holds is malformed, more than the caller's
    // limit is refused, and InflateBuffer allocates more than its single-pass limit only once the stream has shown it
    // holds that many bytes.
    internal static byte[] InflateDeclared(
        byte[] data,
        int offset,
        long declaredSize,
        string formatName,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (declaredSize < 0 || declaredSize > Array.MaxLength)
            throw new ResFormatException(
                formatName,
                4,
                $"The {formatName} header declares {declaredSize} bytes, more than one array holds."
            );
        if (declaredSize > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The {formatName} stream declares {declaredSize} bytes; the limit is {limits.MaxDecompressedBytes}."
            );

        try
        {
            using var zlib = Open();
            return InflateBuffer.Read(zlib, (int)declaredSize, Open, $"The {formatName} stream");
        }
        // A zlib header that asks for a preset dictionary ends in the runtime's internal ZLibException, an IOException;
        // the source is memory, so no other IOException reaches here.
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            throw new ResFormatException(formatName, 8, e.Message, e);
        }

        ZLibStream Open() =>
            new(
                new TokenCheckedStream(new MemoryStream(data, offset, data.Length - offset, writable: false), cancellationToken),
                CompressionMode.Decompress
            );
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return inner.Read(buffer, offset, count);
    }

    public override int Read(Span<byte> buffer)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return inner.Read(buffer);
    }

    public override int ReadByte()
    {
        cancellationToken.ThrowIfCancellationRequested();
        return inner.ReadByte();
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }
}
