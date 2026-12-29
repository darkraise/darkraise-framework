using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Audio.Vorbis;

internal readonly record struct OggPage(long Offset, int HeaderLength, int BodyLength, long Granule, byte Flags, uint Sequence)
{
    public const byte Continued = 1;
    public const byte BeginOfStream = 2;
    public const byte EndOfStream = 4;

    public bool HasGranule => Granule != -1;

    public bool IsContinued => (Flags & Continued) != 0;

    public bool IsEndOfStream => (Flags & EndOfStream) != 0;
}

// The pages of the first Vorbis logical stream, each with a valid CRC, in file order, their sequence numbers increasing
// and their granules never going back. A damaged page, or bytes between pages, is skipped by looking for the next
// capture pattern, and a page that does not advance the stream is skipped too; pages of other logical streams are left out, and the
// index ends at the stream's last page or at the start of the next link of a chained file.
internal static class OggPages
{
    public const int MaxPageBytes = 27 + 255 + (255 * 255);
    private const uint Capture = 0x5367674F; // "OggS"

    // What only looks like the start of a page can cost a whole page's checksum, and may stand every few bytes.
    private const int MaxDamagedPages = 1 << 12;

    private static readonly uint[] CrcTable = BuildCrcTable();

    public static List<OggPage> Index(IByteSource source, AudioLimits limits, CancellationToken cancellationToken) =>
        Index(source, limits, out _, cancellationToken);

    // Tells also whether the next link of a chained file was met, which is not looked for behind the stream's last page.
    public static List<OggPage> Index(
        IByteSource source,
        AudioLimits limits,
        out bool isChained,
        CancellationToken cancellationToken
    )
    {
        isChained = false;
        var pages = new List<OggPage>();
        var buffer = new byte[MaxPageBytes];
        long chosen = -1;
        long offset = 0;
        bool audioStarted = false;
        long lastGranule = -1;
        int damaged = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int length = TryReadPage(source, offset, buffer);
            if (length == 0)
                break;
            if (length < 0)
            {
                if (++damaged > MaxDamagedPages)
                    throw new MalformedFileException("the Ogg file has too many damaged pages.");
                long next = FindCapture(source, offset + 1, cancellationToken);
                if (next < 0)
                    break;
                offset = next;
                continue;
            }

            ReadOnlySpan<byte> page = buffer.AsSpan(0, length);
            byte flags = page[5];
            long granule = BinaryPrimitives.ReadInt64LittleEndian(page[6..]);
            uint pageSerial = BinaryPrimitives.ReadUInt32LittleEndian(page[14..]);
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(page[18..]);
            int headerLength = 27 + page[26];
            if (chosen < 0)
            {
                if (
                    (flags & OggPage.BeginOfStream) != 0
                    && page.Length >= headerLength + 7
                    && IsVorbisIdentification(page[headerLength..])
                )
                    chosen = pageSerial;
            }
            else if ((flags & OggPage.BeginOfStream) != 0 && audioStarted)
            {
                // A new link of a chained file starts once the chosen stream has passed its headers.
                isChained = true;
                break;
            }
            else if (pageSerial != chosen)
            {
                offset += length;
                continue;
            }

            if (pageSerial == chosen)
            {
                // A page that does not advance the stream (a repeated or stray page: its sequence number not past the
                // last page's, or its granule before the last granule) is skipped like a damaged one; kept, it would
                // decode frames already read again (vorbis-decode crash-8ebdd04847e5).
                if (pages.Count > 0 && (sequence <= pages[^1].Sequence || (granule != -1 && granule < lastGranule)))
                {
                    offset += length;
                    continue;
                }

                if (granule != -1)
                    lastGranule = granule;
                if (pages.Count >= limits.MaxPages)
                    throw new AudioLimitExceededException($"the stream has more than {limits.MaxPages} pages, the MaxPages cap.");
                pages.Add(new OggPage(offset, headerLength, length - headerLength, granule, flags, sequence));
                audioStarted |= pages.Count > 1 && granule > 0;
                if ((flags & OggPage.EndOfStream) != 0)
                    break;
            }

            offset += length;
        }

        if (chosen < 0)
            throw new UnsupportedFormatException("the Ogg file holds no Vorbis stream.");
        return pages;
    }

    // The page at offset into buffer, with its length; 0 when no whole page fits before the end; -1 when the bytes there
    // are not a page with a valid CRC.
    public static int TryReadPage(IByteSource source, long offset, byte[] buffer)
    {
        Span<byte> header = buffer.AsSpan(0, 27);
        if (source.ReadAt(offset, header) < 27)
            return 0;
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Capture || header[4] != 0)
            return -1;
        int segments = header[26];
        if (source.ReadAt(offset + 27, buffer.AsSpan(27, segments)) < segments)
            return 0;
        int body = 0;
        for (int i = 0; i < segments; i++)
            body += buffer[27 + i];
        int length = 27 + segments + body;
        if (source.ReadAt(offset + 27 + segments, buffer.AsSpan(27 + segments, body)) < body)
            return 0;
        uint stored = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(22));
        return Crc(buffer.AsSpan(0, length)) == stored ? length : -1;
    }

    private static bool IsVorbisIdentification(ReadOnlySpan<byte> body) =>
        body[0] == 1
        && body[1] == (byte)'v'
        && body[2] == (byte)'o'
        && body[3] == (byte)'r'
        && body[4] == (byte)'b'
        && body[5] == (byte)'i'
        && body[6] == (byte)'s';

    public static long FindCapture(IByteSource source, long from, CancellationToken cancellationToken)
    {
        var chunk = new byte[65_536];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = source.ReadAt(from, chunk);
            if (read < 4)
                return -1;
            int at = chunk.AsSpan(0, read).IndexOf("OggS"u8);
            if (at >= 0)
                return from + at;
            from += read - 3;
        }
    }

    // The CRC field itself counts as zero.
    public static uint Crc(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        for (int i = 0; i < page.Length; i++)
        {
            byte value = i is >= 22 and < 26 ? (byte)0 : page[i];
            crc = (crc << 8) ^ CrcTable[(crc >> 24) ^ value];
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int j = 0; j < 8; j++)
                r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
            table[i] = r;
        }

        return table;
    }
}

internal readonly record struct OggPacket(int Length, int Page, bool LastOnPage);

// Assembles the packets of indexed pages. A packet whose pages are not consecutive is dropped.
internal sealed class OggPacketReader(IByteSource source, List<OggPage> pages, int maxPacketBytes)
{
    private readonly byte[] _page = new byte[OggPages.MaxPageBytes];
    private byte[] _packet = new byte[4096];
    private int _packetLength;
    private bool _partial;
    private int _nextPage;
    private int _loaded = -1;
    private int _segment;
    private int _segments;
    private int _bodyPosition;
    private int _lastCompleting;

    public byte[] Packet => _packet;

    public void Reset(int page)
    {
        _nextPage = page;
        _loaded = -1;
        _partial = false;
        _packetLength = 0;
    }

    public bool TryNext(out OggPacket packet)
    {
        while (true)
        {
            if (_loaded < 0 || _segment >= _segments)
            {
                if (!LoadNext())
                {
                    packet = default;
                    return false;
                }

                continue;
            }

            int size = _page[27 + _segment];
            Append(_page.AsSpan(_bodyPosition, size));
            _bodyPosition += size;
            int segment = _segment++;
            if (size == 255)
                continue;

            _partial = false;
            packet = new OggPacket(_packetLength, _loaded, segment == _lastCompleting);
            _packetLength = 0;
            return true;
        }
    }

    private bool LoadNext()
    {
        if (_nextPage >= pages.Count)
            return false;
        OggPage page = pages[_nextPage];
        bool consecutive = _loaded >= 0 && page.Sequence == pages[_loaded].Sequence + 1;
        if (OggPages.TryReadPage(source, page.Offset, _page) <= 0)
            throw new MalformedFileException($"the Ogg page at {page.Offset} changed after it was indexed.");
        _loaded = _nextPage++;
        _segments = page.HeaderLength - 27;
        _segment = 0;
        _bodyPosition = page.HeaderLength;
        _lastCompleting = -1;
        for (int i = _segments - 1; i >= 0; i--)
        {
            if (_page[27 + i] != 255)
            {
                _lastCompleting = i;
                break;
            }
        }

        if (page.IsContinued && !(_partial && consecutive))
        {
            // The packet this page continues began on a page that is missing or was never read: skip its rest.
            _packetLength = 0;
            while (_segment < _segments)
            {
                int size = _page[27 + _segment++];
                _bodyPosition += size;
                if (size != 255)
                    break;
            }
        }
        else if (!page.IsContinued && _partial)
        {
            _packetLength = 0;
        }

        _partial = false;
        return true;
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        _partial = true;
        int needed = _packetLength + bytes.Length;
        if (needed > maxPacketBytes)
            throw new AudioLimitExceededException($"a packet passes {maxPacketBytes} bytes, the MaxPacketBytes cap.");
        if (needed > _packet.Length)
            Array.Resize(ref _packet, Math.Min(Math.Max(needed, _packet.Length * 2), maxPacketBytes));
        bytes.CopyTo(_packet.AsSpan(_packetLength));
        _packetLength = needed;
    }
}
