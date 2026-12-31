// Origin: https://dechifro.org/dcraw/dcraw.c (parse_crx)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>The picture of a CR3's track, of which nothing has been read but the header.</summary>
/// <param name="Header">The payload of the CMP1 box, for <see cref="LaterDecoders.Crx"/>.</param>
/// <param name="Stream">The track's first sample.</param>
internal sealed record Cr3Picture(byte[] Header, RawStream Stream)
{
    /// <summary>The bytes of a header that this type reads.</summary>
    public const int LeastHeader = 32;

    /// <summary>The width of the stored picture.</summary>
    public uint Width => BinaryPrimitives.ReadUInt32BigEndian(Header.AsSpan(8));

    /// <summary>The height of the stored picture.</summary>
    public uint Height => BinaryPrimitives.ReadUInt32BigEndian(Header.AsSpan(12));

    /// <summary>The colour pattern, as in <see cref="CanonMargins.Of"/>.</summary>
    public int Layout => Header[25] & 3;

    /// <summary>The bits a sample has after the decode; one form of the coder compresses them to fewer.</summary>
    public static int BitsOf(ReadOnlySpan<byte> header)
    {
        const int ExtensionPlace = 56;
        const int DecodedBitsPlace = 84;
        bool isExtended = header.Length > DecodedBitsPlace && (header[32] & 0x80) != 0 && header[25] >> 4 == 4;
        bool isShort = header[26] >> 4 == 3 && isExtended && (header[ExtensionPlace] & 0x40) != 0;
        return header[isShort ? DecodedBitsPlace : 24];
    }
}

/// <summary>The boxes of a CR3 that a decode needs: Canon's own directories, the tracks and the previews.</summary>
internal sealed class Cr3File
{
    private const uint Moov = 0x6D6F6F76;
    private const uint Trak = 0x7472616B;
    private const uint Mdia = 0x6D646961;
    private const uint Minf = 0x6D696E66;
    private const uint Stbl = 0x7374626C;
    private const uint Stsd = 0x73747364;
    private const uint Stsz = 0x7374737A;
    private const uint Stco = 0x7374636F;
    private const uint Co64 = 0x636F3634;
    private const uint Craw = 0x43524157;
    private const uint Ctmd = 0x43544D44;
    private const uint Cmp1 = 0x434D5031;
    private const uint Cmt1 = 0x434D5431;
    private const uint Cmt3 = 0x434D5433;
    private const uint Thmb = 0x54484D42;
    private const uint Prvw = 0x50525657;

    private static readonly Guid s_canon = new("85c0b687-820f-11e0-8111-f4ce462b6a48");
    private static readonly Guid s_preview = new("eaf42b5e-1c98-4b88-b9fb-b7dc406e4d16");

    private readonly IByteSource _source;
    private readonly RawDecodeContext _context;
    private readonly IsoBmffReader _reader;
    private readonly List<(long Offset, long Length, int Width, int Height)> _previews = [];
    private long _names;
    private long _note;
    private RawStream _shotData;

    private Cr3File(IByteSource source, RawDecodeContext context)
    {
        const int MaxDepth = 8;
        const int MaxBoxes = 4096;
        const long MaxPayload = 64 * 1024;
        const long MaxPayloads = 1 << 20;
        _source = source;
        _context = context;
        long most = context.Limits.MaxDecompressedBytes;
        var limits = new ContainerLimits(MaxDepth, 1, Math.Min(MaxPayload, most), Math.Min(MaxPayloads, most), MaxBoxes);
        _reader = IsoBmffReader.Open(source, limits, context.CancellationToken);
        ReadBoxes();
        Names =
            _names != 0
                ? VendorTiff.Open(source, _names, context)
                : throw new MalformedFileException("The CR3 has no directory with the camera's name.");
    }

    /// <summary>The directory with the camera's name and the orientation.</summary>
    public VendorTiff Names { get; }

    /// <summary>The track with the most samples, the first of two with as many; null when the file has none.</summary>
    /// <remarks>The second one of a dual-pixel file is the picture of one half of each pixel.</remarks>
    public Cr3Picture? Picture { get; private set; }

    /// <exception cref="MalformedFileException">A box or the directory with the camera's name is damaged or missing.</exception>
    public static Cr3File Open(IByteSource source, RawDecodeContext context) => new(source, context);

    /// <summary>The camera, by its maker note and the timed metadata of the shot.</summary>
    public CanonCamera ReadCamera() => CanonCamera.Read(Names.Model, _note == 0 ? null : OpenNote(_note), FindColorData());

    /// <summary>The thumbnail, a picture of about 1,600 columns, and the one in full size that has a track of its own.</summary>
    public IReadOnlyList<RawPreview> ReadPreviews()
    {
        var previews = new List<RawPreview>();
        foreach ((long offset, long length, int width, int height) in _previews)
        {
            if (JpegFrame.Read(_source, offset, length) is { IsLossless: false })
                previews.Add(new RawPreview(RawPreviewKind.Jpeg, offset, length, width, height, Names.Orientation));
        }

        return previews;
    }

    private void ReadBoxes()
    {
        // The boxes of the preview's own start after eight bytes.
        const int PreviewSkip = 8;
        foreach (IsoBox box in _reader.TopLevel())
        {
            if (box.Type == Moov)
            {
                foreach (IsoBox part in _reader.Children(box))
                {
                    if (part.UserType == s_canon)
                        ReadCanonBoxes(part);
                    else if (part.Type == Trak)
                        ReadTrack(part);
                }
            }
            else if (box.UserType == s_preview && box.PayloadSize > PreviewSkip)
            {
                foreach (IsoBox part in _reader.Children(box, PreviewSkip))
                {
                    if (part.Type == Prvw)
                        AddPreview(part, 6, 12);
                }
            }
        }
    }

    private void ReadCanonBoxes(IsoBox canon)
    {
        foreach (IsoBox box in _reader.Children(canon))
        {
            switch (box.Type)
            {
                case Cmt1:
                    _names = box.PayloadOffset;
                    break;
                case Cmt3:
                    _note = box.PayloadOffset;
                    break;
                case Thmb:
                    AddPreview(box, 4, 8);
                    break;
            }
        }
    }

    // A header of 16 bytes, with the size at one place and the bytes of the JPEG at another, before the JPEG.
    private void AddPreview(IsoBox box, int sizeAt, int lengthAt)
    {
        const int HeaderBytes = 16;
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (box.PayloadSize < HeaderBytes || _source.ReadAt(box.PayloadOffset, header) < HeaderBytes)
            return;

        long length = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(header[lengthAt..]), box.PayloadSize - HeaderBytes);
        int width = BinaryPrimitives.ReadUInt16BigEndian(header[sizeAt..]);
        int height = BinaryPrimitives.ReadUInt16BigEndian(header[(sizeAt + 2)..]);
        _previews.Add((box.PayloadOffset + HeaderBytes, length, width, height));
    }

    private void ReadTrack(IsoBox track)
    {
        if (Child(track, Mdia) is not { } media || Child(media, Minf) is not { } information)
            return;
        if (Child(information, Stbl) is not { } table || Child(table, Stsd) is not { } descriptions)
            return;
        if (FirstSample(table) is not { } sample)
            return;

        // A version, the flags and the count before the boxes, and the fields of a video sample before those in it.
        const int DescriptionsSkip = 8;
        const int DescriptionSkip = 82;
        foreach (IsoBox description in _reader.Children(descriptions, Math.Min(DescriptionsSkip, descriptions.PayloadSize)))
        {
            if (description.Type == Ctmd && _shotData.Length == 0)
                _shotData = sample;
            if (description.Type != Craw || description.PayloadSize < DescriptionSkip)
                continue;

            IReadOnlyList<IsoBox> parts = _reader.Children(description, DescriptionSkip);
            if (parts.FirstOrDefault(part => part.Type == Cmp1) is { PayloadSize: >= Cr3Picture.LeastHeader } header)
                AddPicture(_reader.ReadPayload(header), sample);
            else
                _previews.Add((sample.Offset, sample.Length, 0, 0));
        }
    }

    private void AddPicture(byte[] header, RawStream sample)
    {
        var picture = new Cr3Picture(header, sample with { Bits = Cr3Picture.BitsOf(header) });
        if (Picture is null || Samples(picture) > Samples(Picture))
            Picture = picture;

        static ulong Samples(Cr3Picture picture) => picture.Width * (ulong)picture.Height;
    }

    private IsoBox? Child(IsoBox parent, uint type)
    {
        foreach (IsoBox box in _reader.Children(parent))
        {
            if (box.Type == type)
                return box;
        }

        return null;
    }

    // The first sample of a track: the burst files of some cameras hold more.
    private RawStream? FirstSample(IsoBox table)
    {
        long length = 0;
        long offset = 0;
        Span<byte> fields = stackalloc byte[16];
        foreach (IsoBox box in _reader.Children(table))
        {
            if (box.Type is not (Stsz or Stco or Co64))
                continue;

            Span<byte> there = fields[..(int)Math.Min(fields.Length, box.PayloadSize)];
            fields.Clear();
            _source.ReadAt(box.PayloadOffset, there);
            uint third = BinaryPrimitives.ReadUInt32BigEndian(fields[8..]);
            uint fourth = BinaryPrimitives.ReadUInt32BigEndian(fields[12..]);
            uint sameSize = BinaryPrimitives.ReadUInt32BigEndian(fields[4..]);
            (length, offset) = box.Type switch
            {
                Stsz => (sameSize != 0 ? sameSize : fourth, offset),
                Stco => (length, third),
                _ => (length, (long)Math.Min((ulong)third << 32 | fourth, long.MaxValue)),
            };
        }

        return length > 0 && offset > 0 && offset < _source.Length && length <= _source.Length - offset
            ? new RawStream(offset, length, 0)
            : null;
    }

    // The timed metadata are records, some of which hold directories; the colour data lies in one that is a maker note.
    private MakerNote? FindColorData()
    {
        const int RecordHeader = 12;
        const int MaxRecords = 256;
        const ushort ColorData = 0x4001;
        long end = _shotData.Offset + _shotData.Length;
        long at = _shotData.Offset;
        Span<byte> header = stackalloc byte[RecordHeader];
        for (int i = 0; i < MaxRecords && end - at > RecordHeader && _source.ReadAt(at, header) == RecordHeader; i++)
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (size < RecordHeader || size > end - at)
                return null;
            if (BinaryPrimitives.ReadUInt16LittleEndian(header[4..]) is >= 7 and <= 9)
            {
                if (FindNote(at + RecordHeader, at + size, ColorData) is { } note)
                    return note;
            }

            at += size;
        }

        return null;
    }

    private MakerNote? FindNote(long at, long end, ushort tag)
    {
        const int PartHeader = 8;
        const int MaxParts = 64;
        const uint MakerNoteTag = 0x927C;
        Span<byte> header = stackalloc byte[PartHeader];
        for (int i = 0; i < MaxParts && end - at > PartHeader && _source.ReadAt(at, header) == PartHeader; i++)
        {
            long size = BinaryPrimitives.ReadUInt32LittleEndian(header);
            if (size < PartHeader || size > end - at)
                return null;
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) == MakerNoteTag
                && OpenNote(at + PartHeader) is { } note
                && note.Has(tag)
            )
            {
                return note;
            }

            at += size;
        }

        return null;
    }

    // Here a maker note is a TIFF structure of its own.
    private MakerNote? OpenNote(long offset)
    {
        const int HeaderBytes = 8;
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (_source.ReadAt(offset, header) < HeaderBytes || !(header.StartsWith("II"u8) || header.StartsWith("MM"u8)))
            return null;

        bool littleEndian = header[0] == (byte)'I';
        long directory =
            offset
            + (
                littleEndian
                    ? BinaryPrimitives.ReadUInt32LittleEndian(header[4..])
                    : BinaryPrimitives.ReadUInt32BigEndian(header[4..])
            );
        return MakerNote.Open(_source, directory, _source.Length - directory, offset, littleEndian, "Canon", _context);
    }
}
