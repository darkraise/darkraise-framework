using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Media.Ogg;

namespace Darkraise.Audio.Metadata.Ogg;

/// <summary>The comments of the first Vorbis or Opus stream of an Ogg file: its second packet.</summary>
internal sealed class OggTags
{
    private const int MaxSegments = 255;
    private const byte Continued = OggPage.Continued;

    // How far from the end the last page of the stream is looked for.
    private const int EndBytes = 1 << 20;
    private const int MaxEndPages = 1000;
    private const int MaxDamagedPages = 1000;

    private readonly TagSource _source;
    private readonly bool _isOpus;
    private readonly uint _serial;
    private readonly long _headersStart;
    private readonly long _headersEnd;
    private readonly int _pages;
    private readonly uint _sequence;
    private readonly bool _isShared;
    private readonly List<(long Offset, int Length)> _foreign = [];
    private readonly VorbisComment _comment;
    private readonly byte[] _setup = [];

    internal OggTags(TagSource source)
    {
        _source = source;
        var page = new byte[OggPages.MaxPageBytes];
        long offset = 0;
        ReadOnlySpan<byte> first = default;
        // The first pages of all streams stand before all others.
        while (true)
        {
            int length = OggPages.TryReadPage(source.Bytes, offset, page);
            if (length <= 0 || (page[5] & OggPage.First) == 0)
                throw new UnsupportedFormatException("The Ogg file has no Vorbis and no Opus sound.");
            source.CountItem();
            first = page.AsSpan(27 + page[26], length - 27 - page[26]);
            offset += length;
            _isOpus = first.StartsWith("OpusHead"u8);
            if (_isOpus || first.StartsWith("\u0001vorbis"u8))
                break;
        }

        _serial = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(14));
        if (first.Length < (_isOpus ? 19 : 30))
            throw new MalformedFileException("The header of the Ogg file is too short.");
        uint rate = _isOpus ? 48_000 : BinaryPrimitives.ReadUInt32LittleEndian(first[12..]);
        int skipped = _isOpus ? BinaryPrimitives.ReadUInt16LittleEndian(first[10..]) : 0;

        var packets = new List<byte[]>();
        using var packet = new MemoryStream();
        while (packets.Count < (_isOpus ? 1 : 2))
        {
            int length = OggPages.TryReadPage(source.Bytes, offset, page);
            if (length <= 0)
                throw new MalformedFileException("The headers of the Ogg file are cut off or damaged.");
            source.CountItem();
            if (BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(14)) != _serial)
            {
                if (_pages > 0)
                    _foreign.Add((offset, length));
                offset += length;
                continue;
            }

            if (_pages++ == 0)
            {
                _headersStart = offset;
                _sequence = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(18));
            }

            source.CountBytes(length);
            int at = 27 + page[26];
            for (int segment = 0; segment < page[26]; segment++)
            {
                if (packets.Count == (_isOpus ? 1 : 2))
                {
                    _isShared = true;
                    break;
                }

                int size = page[27 + segment];
                packet.Write(page, at, size);
                at += size;
                if (size == 255)
                    continue;
                packets.Add(packet.ToArray());
                packet.SetLength(0);
            }

            offset += length;
        }

        _headersEnd = offset;
        if (_headersStart == 0)
            throw new MalformedFileException("The Ogg file has no comments.");
        if (!_isOpus)
            _setup = packets[1];
        ReadOnlySpan<byte> mark = _isOpus ? "OpusTags"u8 : "\u0003vorbis"u8;
        if (!packets[0].AsSpan().StartsWith(mark))
            throw new MalformedFileException("The second packet of the Ogg file does not hold its comments.");
        _comment = VorbisComment.Parse(packets[0].AsSpan(mark.Length), source);
        long begin = skipped + OggReader.FindBegin(source.Bytes, _serial);
        long? end = FindEnd(page);
        Info = new(
            _isOpus ? AudioFormat.OggOpus : AudioFormat.OggVorbis,
            rate == 0 || end is not { } frames || frames < begin ? null : TagFields.ReadSeconds((double)(frames - begin) / rate),
            _comment.Read([], source)
        );
    }

    internal AudioTagInfo Info { get; }

    // The place of the last frame is in the last page of the stream.
    private long? FindEnd(byte[] page)
    {
        long start = Math.Max(_headersEnd, _source.Length - EndBytes);
        var bytes = new byte[Math.Max(_source.Length - start, 0)];
        ReadOnlySpan<byte> left = bytes.AsSpan(0, _source.Bytes.ReadAt(start, bytes));
        // Each try can read a page of 64 KiB.
        for (int tries = 0; tries < MaxEndPages && left.LastIndexOf("OggS"u8) is >= 0 and var at; tries++)
        {
            int length = OggPages.TryReadPage(_source.Bytes, start + at, page);
            if (length > 0 && BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(14)) == _serial)
            {
                long frame = BinaryPrimitives.ReadInt64LittleEndian(page.AsSpan(6));
                if (frame >= 0)
                    return frame;
            }

            left = left[..at];
        }

        return null;
    }

    internal void Write(TagChanges changes, Stream destination)
    {
        if (_isShared)
            throw new UnsupportedFormatException(
                "The sound of the Ogg file begins on a page of its headers; its tags cannot be written."
            );
        _comment.Apply(changes, withPictures: true);
        using var packet = new MemoryStream();
        packet.Write(_isOpus ? "OpusTags"u8 : "\u0003vorbis"u8);
        // Behind the comments, Vorbis has a bit that ends them, and Opus may have what an encoder wants to be kept.
        if (!_isOpus)
            _comment.Rest = [1];
        else if (_comment.Rest is not [var kept, ..] || (kept & 1) == 0)
            _comment.Rest = [];
        packet.Write(_comment.Write());

        _source.Copy(0, _headersStart, destination);
        int count = WritePages(destination, _isOpus ? [packet.ToArray()] : [packet.ToArray(), _setup]);
        foreach ((long offset, int length) in _foreign)
            _source.Copy(offset, length, destination);
        if (count == _pages)
            _source.Copy(_headersEnd, _source.Length - _headersEnd, destination);
        else
            CopyNumbered(destination, (uint)(count - _pages));
    }

    private int WritePages(Stream destination, byte[][] packets)
    {
        var sizes = new List<byte>();
        var ends = new HashSet<int>();
        foreach (byte[] packet in packets)
        {
            for (int left = packet.Length; ; left -= 255)
            {
                sizes.Add((byte)Math.Min(left, 255));
                if (left < 255)
                    break;
            }

            ends.Add(sizes.Count - 1);
        }

        byte[] all = [.. packets.SelectMany(packet => packet)];
        var page = new byte[OggPages.MaxPageBytes];
        int written = 0,
            count = 0;
        for (int start = 0; start < sizes.Count; start += MaxSegments)
        {
            int segments = Math.Min(MaxSegments, sizes.Count - start);
            int body = 0;
            bool hasEnd = false;
            for (int i = 0; i < segments; i++)
            {
                page[27 + i] = sizes[start + i];
                body += sizes[start + i];
                hasEnd |= ends.Contains(start + i);
            }

            "OggS"u8.CopyTo(page);
            page[4] = 0;
            page[5] = start > 0 && !ends.Contains(start - 1) ? Continued : (byte)0;
            BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), hasEnd ? 0 : -1);
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(14), _serial);
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(18), _sequence + (uint)count++);
            page[26] = (byte)segments;
            all.AsSpan(written, body).CopyTo(page.AsSpan(27 + segments));
            written += body;
            Seal(destination, page.AsSpan(0, 27 + segments + body));
        }

        return count;
    }

    private static void Seal(Stream destination, Span<byte> page)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(page[22..], OggPages.Crc(page));
        destination.Write(page);
    }

    // The pages of the stream count on from another number.
    private void CopyNumbered(Stream destination, uint added)
    {
        var page = new byte[OggPages.MaxPageBytes];
        long offset = _headersEnd;
        int damaged = 0;
        while (offset < _source.Length)
        {
            int length = OggPages.TryReadPage(_source.Bytes, offset, page);
            if (length <= 0)
            {
                // What is no page stays as it is. Each try may read a whole page's length, so there is an end to them.
                if (++damaged > MaxDamagedPages)
                    throw new MalformedFileException("The Ogg file has too many damaged pages.");
                long next = OggPages.FindCapture(_source.Bytes, offset + 1, CancellationToken.None);
                if (next < 0)
                    break;
                _source.Copy(offset, next - offset, destination);
                offset = next;
                continue;
            }

            bool isOwn = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(14)) == _serial;
            // The next stream of a file that is several in a row may have the same number.
            if (isOwn && (page[5] & OggPage.First) != 0)
                break;
            if (isOwn)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(
                    page.AsSpan(18),
                    BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(18)) + added
                );
                Seal(destination, page.AsSpan(0, length));
            }
            else
                destination.Write(page, 0, length);
            offset += length;
        }

        _source.Copy(offset, _source.Length - offset, destination);
    }
}
