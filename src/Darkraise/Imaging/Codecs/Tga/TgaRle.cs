using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Tga;

// Run-length pixel data (types 9, 10 and 11): packets of 1 to 128 pixels, each a run of one pixel or that many raw
// pixels, which may cross row ends. The data is read through one buffer and never held whole. A top-down file is
// decoded in one pass. A bottom-up file stores the image's last row first while the sink takes rows top-down, so a
// first pass over the packets records where each band's data starts, and each band is then decoded alone. A band
// starts zeroed: data that stops before the last pixel leaves the rest zero, a pixel the file does not hold whole
// included, and a packet holding more pixels than the image has left keeps the ones that fit. What follows the last
// pixel is not read.
internal static class TgaRle
{
    internal const string CorruptCode = "tga.corrupt-rle";

    private const int BandRows = TgaCodec.BandRows;
    private const int InputBytes = 65_536;

    // Where the data is read next. Left is the pixels the packet at Packet still owes: copies of Pixel, the bytes of
    // one delivered pixel, when it is a run, and stored pixels from Position on otherwise.
    private struct Cursor
    {
        public long Position;
        public long Packet;
        public int Left;
        public bool Run;
        public uint Pixel;
    }

    // One window of the file, refilled where a read leaves it.
    private ref struct Input(IByteSource source, byte[] buffer)
    {
        private readonly IByteSource _source = source;
        private readonly byte[] _buffer = buffer;
        private long _at;
        private int _held;

        public readonly long Length => _source.Length;

        // The file's bytes from position on: at least want of them, unless the file ends first.
        public ReadOnlySpan<byte> Peek(long position, int want)
        {
            long skip = position - _at;
            if (skip < 0 || skip + want > _held)
            {
                int length = (int)Math.Clamp(_source.Length - position, 0, InputBytes);
                if (length > 0 && _source.ReadAt(position, _buffer.AsSpan(0, length)) < length)
                    throw new MalformedFileException("The source ended before the length it reports.");
                _at = position;
                _held = length;
                skip = 0;
            }
            return _buffer.AsSpan((int)skip, _held - (int)skip);
        }
    }

    // Decodes the packets into the sink, band by band; the warning of data that is damaged, or null.
    internal static DecodeWarning? Decode(IByteSource source, in TgaHeader tga, IPixelSink sink, CancellationToken ct)
    {
        int height = tga.Height;
        int stride = tga.Width * tga.OutputBytes;
        byte[] buffer = CodecBuffers.Rent(InputBytes);
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, height));
        try
        {
            var input = new Input(source, buffer);
            DecodeWarning? damage = null;
            Cursor[]? starts = tga.TopDown ? null : Scan(ref input, in tga, ct, out damage);
            var cursor = new Cursor { Position = tga.PixelOffset };
            bool whole = true;
            for (int y = 0; y < height; y += BandRows)
            {
                CodecCheckpoints.Check(CodecCheckpoints.TgaBand, y, ct);
                int rows = Math.Min(BandRows, height - y);
                Span<byte> pixels = band.AsSpan(0, rows * stride);
                // Zeros are written: the pooled buffer holds whatever its last user left.
                pixels.Clear();
                if (starts is not null)
                    cursor = starts[y / BandRows];
                whole &= Fill(ref input, ref cursor, pixels, rows, in tga);
                TgaCodec.Deliver(sink, y, rows, pixels, in tga);
            }
            return starts is null ? Damage(!whole, cursor, source.Length) : damage;
        }
        finally
        {
            CodecBuffers.Return(buffer);
            CodecBuffers.Return(band);
        }
    }

    // The first pass of a bottom-up file: walks every packet without decoding a raw pixel, and records the cursor at
    // the first stored pixel of each band, which may lie inside a packet.
    private static Cursor[] Scan(ref Input input, in TgaHeader tga, CancellationToken ct, out DecodeWarning? damage)
    {
        int size = tga.PixelBytes;
        long total = (long)tga.Width * tga.Height;
        var starts = new Cursor[(tga.Height + BandRows - 1) / BandRows];
        var cursor = new Cursor { Position = tga.PixelOffset };
        int next = starts.Length - 1;
        long boundary = 0;
        long done = 0;
        long checkedAt = 0;
        bool cut = false;
        while (done < total)
        {
            if (done == boundary)
            {
                starts[next--] = cursor;
                boundary = next >= 0 ? BandStart(next, in tga) : total;
            }
            if (cursor.Left == 0 && !Open(ref input, ref cursor, in tga))
            {
                cut = true;
                break;
            }
            int take = (int)Math.Min(cursor.Left, boundary - done);
            if (!cursor.Run)
            {
                int held = (int)Math.Min(take, (input.Length - cursor.Position) / size);
                cursor.Position += held * size;
                if (held < take)
                {
                    cursor.Left -= held;
                    cut = true;
                    break;
                }
            }
            cursor.Left -= take;
            done += take;
            long consumed = cursor.Position - tga.PixelOffset;
            if (cursor.Left == 0 && consumed - checkedAt >= CodecCheckpoints.InputInterval)
            {
                CodecCheckpoints.Check(CodecCheckpoints.TgaRleScan, consumed, ct);
                checkedAt = consumed;
            }
        }
        // A band the data never reached starts where the data stopped, and so decodes nothing.
        while (next >= 0)
            starts[next--] = cursor;
        damage = Damage(cut, cursor, input.Length);
        return starts;
    }

    // The first stored pixel of the band that holds the image rows from k * BandRows on. The image's last band is
    // stored first.
    private static long BandStart(int k, in TgaHeader tga) =>
        (long)(tga.Height - Math.Min((k + 1) * BandRows, tga.Height)) * tga.Width;

    // Decodes the pixels of a band's rows from the cursor on, in stored order: row by row from the band's top for a
    // top-down file, from its bottom otherwise. False when the data stops first.
    private static bool Fill(ref Input input, ref Cursor cursor, Span<byte> band, int rows, in TgaHeader tga)
    {
        int width = tga.Width;
        int size = tga.PixelBytes;
        int outSize = tga.OutputBytes;
        int pixels = rows * width;
        int filled = 0;
        while (filled < pixels)
        {
            if (cursor.Left == 0 && !Open(ref input, ref cursor, in tga))
                return false;
            int row = filled / width;
            int x = filled - (row * width);
            int take = Math.Min(cursor.Left, width - x);
            int bandRow = tga.TopDown ? row : rows - 1 - row;
            Span<byte> target = band.Slice(((bandRow * width) + x) * outSize, take * outSize);
            if (cursor.Run)
            {
                Repeat(target, cursor.Pixel, outSize);
            }
            else
            {
                ReadOnlySpan<byte> stored = input.Peek(cursor.Position, take * size);
                int held = Math.Min(take, stored.Length / size);
                tga.Convert(stored, target, held);
                cursor.Position += held * size;
                if (held < take)
                {
                    cursor.Left -= held;
                    return false;
                }
            }
            cursor.Left -= take;
            filled += take;
        }
        return true;
    }

    // Reads the header of the packet at the cursor, and the pixel of a run. False, with the cursor unmoved, when the
    // file does not hold them whole.
    private static bool Open(ref Input input, ref Cursor cursor, in TgaHeader tga)
    {
        int size = tga.PixelBytes;
        ReadOnlySpan<byte> packet = input.Peek(cursor.Position, 1 + size);
        if (packet.IsEmpty)
            return false;
        bool run = (packet[0] & 0x80) != 0;
        if (run)
        {
            if (packet.Length < 1 + size)
                return false;
            Span<byte> pixel = stackalloc byte[4];
            pixel.Clear();
            tga.Convert(packet[1..], pixel, 1);
            cursor.Pixel = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
        }
        cursor.Packet = cursor.Position;
        cursor.Position += run ? 1 + size : 1;
        cursor.Run = run;
        cursor.Left = (packet[0] & 0x7F) + 1;
        return true;
    }

    private static void Repeat(Span<byte> target, uint pixel, int size)
    {
        if (size == 1)
        {
            target.Fill((byte)pixel);
            return;
        }
        Span<byte> one = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(one, pixel);
        if (size == 4)
            MemoryMarshal.Cast<byte, uint>(target).Fill(MemoryMarshal.Read<uint>(one));
        else
            MemoryMarshal.Cast<byte, ushort>(target).Fill(MemoryMarshal.Read<ushort>(one));
    }

    // The warning of data that stopped before the last pixel, or whose last packet holds more pixels than were left.
    private static DecodeWarning? Damage(bool cut, Cursor cursor, long sourceLength)
    {
        if (cut)
            return new DecodeWarning(
                TgaCodec.TruncatedCode,
                $"the run-length data stops before the last pixel at byte {sourceLength}"
            );
        return cursor.Left > 0
            ? new DecodeWarning(CorruptCode, $"the packet at byte {cursor.Packet} holds more pixels than the image has left")
            : null;
    }
}
