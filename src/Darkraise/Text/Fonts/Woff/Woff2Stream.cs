using System.Buffers;
using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// The Brotli stream that holds every table of a WOFF2 font, unpacked from its start and fetched from the file only as far
// as it is read. What is unpacked, kept or not, is charged to the load first.
internal sealed class Woff2Stream(FontBytes file, Woff2Directory directory, LoadContext context) : IDisposable
{
    private const int InputBytes = 65_536;
    private const int BytesPerTokenCheck = 1_048_576;

    private BrotliDecoder _decoder;
    private ReadOnlyMemory<byte> _input;
    private long _offset = directory.StreamOffset;
    private long _left = directory.StreamLength;
    private bool _isDone;

    // The first `count` tables as the stream holds them; those that are not kept are null.
    public static byte[]?[] Unpack(
        FontBytes file,
        Woff2Directory directory,
        int count,
        Func<uint, bool> isKept,
        LoadContext context
    )
    {
        using var stream = new Woff2Stream(file, directory, context);
        var tables = new byte[]?[count];
        byte[] passedOver = [];
        for (int i = 0; i < count; i++)
        {
            Woff2Table table = directory.Tables[i];
            context.Charge(table.StoredLength, $"{SfntTag.ToText(table.Tag)} table");
            if (isKept(table.Tag))
            {
                tables[i] = AllocationHook.Allocate<byte>(table.StoredLength);
                stream.Read(tables[i]);
                continue;
            }

            if (passedOver.Length == 0)
            {
                passedOver = new byte[InputBytes];
            }

            for (int left = (int)table.StoredLength; left > 0; left -= passedOver.Length)
            {
                stream.Read(passedOver.AsSpan(0, Math.Min(left, passedOver.Length)));
            }
        }

        if (count == directory.Tables.Length)
        {
            stream.CheckEnd();
        }

        return tables;
    }

    public void Dispose() => _decoder.Dispose();

    private void Read(Span<byte> target)
    {
        while (!target.IsEmpty)
        {
            target = target[Decompress(target[..Math.Min(target.Length, BytesPerTokenCheck)])..];
        }
    }

    // Brotli says that the stream is over only when it is asked for more.
    private void CheckEnd()
    {
        Span<byte> more = stackalloc byte[1];
        while (!_isDone)
        {
            if (Decompress(more) > 0)
            {
                throw new MalformedFileException("The WOFF2 font's tables unpack to more bytes than they declare.");
            }
        }
    }

    private int Decompress(Span<byte> target)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (_isDone)
        {
            throw new MalformedFileException("The WOFF2 font's tables unpack to fewer bytes than they declare.");
        }

        OperationStatus status = _decoder.Decompress(_input.Span, target, out int consumed, out int written);
        _input = _input[consumed..];
        _isDone = status == OperationStatus.Done;
        if (status == OperationStatus.InvalidData)
        {
            throw new MalformedFileException("The WOFF2 font's tables are not valid Brotli data.");
        }

        // The decoder asks for more when it has read its input, before all it made of it was taken.
        if (status == OperationStatus.NeedMoreData && written == 0)
        {
            Fetch();
        }

        return written;
    }

    private void Fetch()
    {
        if (_left == 0)
        {
            throw new MalformedFileException("The WOFF2 font's tables end inside their Brotli data.");
        }

        int length = (int)Math.Min(_left, InputBytes);
        _input = file.Read(_offset, length, "compressed tables");
        _offset += length;
        _left -= length;
    }
}
