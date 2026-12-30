// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/jp2.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The boxes of ITU-T T.800 Annex I. Ported from jp2.c.
internal static class Jp2Boxes
{
    // The bytes that tell a JP2 file (the signature box) or a codestream (SOC and SIZ).
    internal const int SniffLength = 12;

    private const uint FileTypeBox = 0x66747970; // "ftyp"
    private const uint HeaderBox = 0x6A703268; // "jp2h"
    private const uint ImageHeaderBox = 0x69686472; // "ihdr"
    private const uint BitsPerComponentBox = 0x62706363; // "bpcc"
    private const uint ColourBox = 0x636F6C72; // "colr"
    private const uint PaletteBox = 0x70636C72; // "pclr"
    private const uint MappingBox = 0x636D6170; // "cmap"
    private const uint DefinitionsBox = 0x63646566; // "cdef"
    private const uint CodestreamBox = 0x6A703263; // "jp2c"
    private const uint UuidBox = 0x75756964; // "uuid"
    private const uint Jp2Brand = 0x6A703220; // "jp2 "
    private const uint JphBrand = 0x6A706820; // "jph "

    private const int BoxHeaderBytes = 8;
    private const int UuidBytes = 16;

    // The payload of a CIELab colr box with its ranges: METH, PREC, APPROX, EnumCS and seven values, the last of them the
    // illuminant.
    private const int LabColourBytes = 35;
    private const uint IlluminantD50 = 0x00443530;

    private static ReadOnlySpan<byte> SignatureBox => [0, 0, 0, 12, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A];

    private static ReadOnlySpan<byte> CodestreamStart => [0xFF, 0x4F, 0xFF, 0x51];

    private static ReadOnlySpan<byte> ExifId => "JpgTiffExif->JP2"u8;

    // be7acfcb-97a9-42e8-9c71-999491e3afac
    private static ReadOnlySpan<byte> XmpId =>
        [0xBE, 0x7A, 0xCF, 0xCB, 0x97, 0xA9, 0x42, 0xE8, 0x9C, 0x71, 0x99, 0x94, 0x91, 0xE3, 0xAF, 0xAC];

    internal static bool IsJpeg2000(ReadOnlySpan<byte> head) => head.StartsWith(SignatureBox) || head.StartsWith(CodestreamStart);

    // Finds the codestream and reads the jp2h box before it, the boxes of jp2h that stand between it and the codestream
    // by mistake, as OpenJPEG does, and the EXIF and XMP boxes, also behind the codestream. Walks the top-level boxes
    // itself, at most MaxItems of them: IsoBmffReader refuses a box that passes the end, which a truncated file's jp2c box
    // does. That box is kept with its declared length; any other box that passes the end or is shorter than its header, and
    // a rest of fewer than 8 bytes, end the walk. The boxes inside jp2h are read through IsoBmffReader.
    // Boxes read into memory are held to MaxMetadataBytes. A damaged colr, cdef or uuid box is
    // dropped with Jpeg2000Warnings.Damaged; a missing jp2h or jp2c box, or a palette that does not fit, throws
    // MalformedFileException. A palette of more than 31 bits throws UnsupportedFormatException, and so does a missing box
    // in a file whose ftyp box names no brand that has it, such as Motion JPEG 2000.
    internal static Jp2File Read(
        IByteSource source,
        DecodeLimits limits,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> head = stackalloc byte[SniffLength];
        head = head[..source.ReadAt(0, head)];
        if (head.StartsWith(CodestreamStart))
            return new Jp2File
            {
                IsContainer = false,
                CodestreamOffset = 0,
                CodestreamLength = source.Length,
            };
        if (!head.StartsWith(SignatureBox))
            throw new MalformedFileException("The file starts with neither a JPEG 2000 signature box nor a codestream.");
        return new BoxWalk(source, limits, warnings, cancellationToken).Read();
    }

    // Writes the signature, file type and header boxes, the metadata boxes and the jp2c box's header, all before the
    // codestream. file: Colour, Definitions, Exif and Xmp are written, the rest ignored. codestreamLength: the bytes the
    // caller writes next, 0 to 2^32 - 9. The length of what this writes does not depend on it, so a caller learns
    // Jpeg2000Encoder.Encode's precedingBytes by writing once with 0, and without Exif, Xmp and a profile in Colour, which
    // do not count into a ratio.
    internal static void WriteBefore(Stream output, CodestreamHeader header, Jp2File file, long codestreamLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(codestreamLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(codestreamLength, uint.MaxValue - BoxHeaderBytes);
        using var boxes = new MemoryStream();
        boxes.Write(SignatureBox);
        WriteBoxHeader(boxes, FileTypeBox, 12);
        WriteUInt32(boxes, Jp2Brand);
        WriteUInt32(boxes, 0);
        WriteUInt32(boxes, Jp2Brand);

        using var inner = new MemoryStream();
        WriteImageHeader(inner, header);
        WriteColour(inner, file.Colour);
        WriteDefinitions(inner, file.Definitions);
        WriteBoxHeader(boxes, HeaderBox, inner.Length);
        inner.WriteTo(boxes);

        WriteUuid(boxes, ExifId, file.Exif);
        WriteUuid(boxes, XmpId, file.Xmp);
        WriteBoxHeader(boxes, CodestreamBox, codestreamLength);
        boxes.WriteTo(output);
    }

    internal static void Warn(List<DecodeWarning> warnings, string code, string message)
    {
        if (!warnings.Exists(warning => warning.Code == code))
            warnings.Add(new DecodeWarning(code, message));
    }

    // The depth byte of the ihdr, bpcc and pclr boxes.
    private static byte DepthByte(CodestreamComponent component) =>
        (byte)(component.Precision - 1 | (component.Signed ? 0x80 : 0));

    private static void WriteImageHeader(Stream output, CodestreamHeader header)
    {
        IReadOnlyList<CodestreamComponent> components = header.Components;
        byte depth = DepthByte(components[0]);
        bool varies = components.Any(component => DepthByte(component) != depth);
        WriteBoxHeader(output, ImageHeaderBox, 14);
        WriteUInt32(output, (uint)header.Image.Height);
        WriteUInt32(output, (uint)header.Image.Width);
        WriteUInt16(output, components.Count);

        // The depth, the only compression type there is, a known colour space, and no intellectual property box.
        output.Write([varies ? (byte)0xFF : depth, 7, 0, 0]);
        if (!varies)
            return;
        WriteBoxHeader(output, BitsPerComponentBox, components.Count);
        foreach (CodestreamComponent component in components)
            output.WriteByte(DepthByte(component));
    }

    private static void WriteColour(Stream output, Jp2Colour colour)
    {
        if (colour.Space == Jp2ColourSpace.Icc)
        {
            byte[] profile = colour.Profile ?? [];
            WriteBoxHeader(output, ColourBox, 3 + profile.Length);
            output.Write([2, 0, 0]);
            output.Write(profile);
            return;
        }

        WriteBoxHeader(output, ColourBox, colour.Lab is null ? 7 : LabColourBytes);
        output.Write([1, 0, 0]);
        WriteUInt32(
            output,
            colour.Space switch
            {
                Jp2ColourSpace.Cmyk => 12,
                Jp2ColourSpace.Lab => 14,
                Jp2ColourSpace.Srgb => 16,
                Jp2ColourSpace.Gray => 17,
                Jp2ColourSpace.Sycc => 18,
                Jp2ColourSpace.Eycc => 24,
                _ => 0,
            }
        );
        if (colour.Lab is not { } lab)
            return;
        ReadOnlySpan<uint> values = [lab.RangeL, lab.OffsetL, lab.RangeA, lab.OffsetA, lab.RangeB, lab.OffsetB, IlluminantD50];
        foreach (uint value in values)
            WriteUInt32(output, value);
    }

    private static void WriteDefinitions(Stream output, IReadOnlyList<Jp2ChannelDefinition> definitions)
    {
        if (definitions.Count == 0)
            return;
        WriteBoxHeader(output, DefinitionsBox, 2 + 6L * definitions.Count);
        WriteUInt16(output, definitions.Count);
        foreach (Jp2ChannelDefinition definition in definitions)
        {
            WriteUInt16(output, definition.Channel);
            WriteUInt16(output, definition.Kind == Jp2ChannelKind.Unspecified ? ushort.MaxValue : (int)definition.Kind);
            WriteUInt16(output, definition.Colour);
        }
    }

    private static void WriteUuid(Stream output, ReadOnlySpan<byte> id, byte[]? payload)
    {
        if (payload is not { Length: > 0 })
            return;
        WriteBoxHeader(output, UuidBox, (long)UuidBytes + payload.Length);
        output.Write(id);
        output.Write(payload);
    }

    private static void WriteBoxHeader(Stream output, uint type, long payloadLength)
    {
        WriteUInt32(output, checked((uint)(BoxHeaderBytes + payloadLength)));
        WriteUInt32(output, type);
    }

    private static void WriteUInt32(Stream output, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        output.Write(bytes);
    }

    private static void WriteUInt16(Stream output, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, checked((ushort)value));
        output.Write(bytes);
    }

    private sealed class BoxWalk(
        IByteSource source,
        DecodeLimits limits,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        private readonly IsoBmffReader _reader = IsoBmffReader.Open(
            source,
            limits.ToContainerLimits() with
            {
                MaxValueBytes = limits.MaxMetadataBytes,
                MaxTotalBytes = limits.MaxMetadataBytes,
                MaxEntries = limits.MaxItems,
            },
            cancellationToken
        );

        // The brand, the version and the first compatible brands of an ftyp box.
        private const int FileTypeBytes = 256;

        private IsoBox? _fileType;
        private bool _hasHeader;
        private Jp2Colour? _colour;
        private Jp2Palette? _palette;
        private Jp2ChannelSource[]? _channels;
        private Jp2ChannelDefinition[]? _definitions;
        private byte[]? _exif;
        private byte[]? _xmp;

        internal Jp2File Read()
        {
            (long Offset, long Length)? codestream = null;
            Span<byte> head = stackalloc byte[16];
            long at = 0;
            for (int count = 0; ; count++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long left = source.Length - at;
                int read = source.ReadAt(at, head);
                if (read < BoxHeaderBytes)
                    break;
                if (count >= limits.MaxItems)
                    throw new ImageLimitExceededException($"The JP2 file holds more boxes than the limit of {limits.MaxItems}.");
                long size = BinaryPrimitives.ReadUInt32BigEndian(head);
                uint type = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
                int headerBytes = BoxHeaderBytes;
                if (size == 1)
                {
                    if (read < 16)
                        break;
                    size = (long)Math.Min(BinaryPrimitives.ReadUInt64BigEndian(head[8..]), long.MaxValue);
                    headerBytes = 16;
                }
                else if (size == 0)
                {
                    size = left;
                }

                if (size < headerBytes)
                    break;
                if (type == CodestreamBox)
                    codestream ??= (at + headerBytes, size - headerBytes);
                if (size > left)
                    break;

                var box = new IsoBox(type, at, headerBytes, size, null);
                if (type == FileTypeBox)
                    _fileType ??= box;
                else if (type == UuidBox)
                    ReadUuid(box);
                else if (codestream is null && type == HeaderBox)
                    ReadHeader(box);
                else if (codestream is null && _hasHeader)
                    ReadHeaderChild(box);
                at += size;
            }

            if (!_hasHeader)
                throw Incomplete("no header box before its codestream");
            if (codestream is not { } found)
                throw Incomplete("no codestream");
            CheckPalette();
            return new Jp2File
            {
                IsContainer = true,
                CodestreamOffset = found.Offset,
                CodestreamLength = found.Length,
                Colour = _colour ?? new Jp2Colour(Jp2ColourSpace.Unspecified),
                Palette = _palette,
                Channels = _channels,
                Definitions = _definitions ?? [],
                Exif = _exif,
                Xmp = _xmp,
            };
        }

        private FileFormatException Incomplete(string what)
        {
            Span<byte> data = stackalloc byte[FileTypeBytes];
            if (_fileType is { } box)
                data = data[..source.ReadAt(box.PayloadOffset, data[..(int)Math.Min(box.PayloadSize, data.Length)])];
            if (_fileType is null || data.Length < 4)
                return new MalformedFileException($"The JP2 file holds {what}.");
            uint brand = BinaryPrimitives.ReadUInt32BigEndian(data);
            bool known = brand is Jp2Brand or JphBrand;
            for (int at = 8; at + 4 <= data.Length; at += 4)
                known |= BinaryPrimitives.ReadUInt32BigEndian(data[at..]) is Jp2Brand or JphBrand;
            return known
                ? new MalformedFileException($"The JP2 file holds {what}.")
                : new UnsupportedFormatException(
                    $"The JPEG 2000 file holds {what}, and its brand '{IsoBmffReader.TypeNameOf(brand)}' is not supported."
                );
        }

        private void ReadHeader(IsoBox box)
        {
            foreach (IsoBox child in _reader.Children(box))
                ReadHeaderChild(child);
            _hasHeader = true;
        }

        // The ihdr and bpcc boxes repeat what the codestream says, which holds where they differ.
        private void ReadHeaderChild(IsoBox box)
        {
            switch (box.Type)
            {
                case ColourBox:
                    ReadColour(box);
                    break;
                case DefinitionsBox:
                    ReadDefinitions(box);
                    break;
                case PaletteBox:
                    _palette = _palette is null
                        ? ReadPalette(box)
                        : throw new MalformedFileException("The JP2 file holds two palettes.");
                    break;
                case MappingBox:
                    _channels = _channels is null
                        ? ReadMapping(box)
                        : throw new MalformedFileException("The JP2 file holds two component mappings.");
                    break;
            }
        }

        // The first box whose method and colour space are known counts.
        private void ReadColour(IsoBox box)
        {
            if (_colour is not null)
                return;
            Span<byte> data = stackalloc byte[LabColourBytes];
            data = data[..source.ReadAt(box.PayloadOffset, data[..(int)Math.Min(box.PayloadSize, data.Length)])];
            if (data.Length < 3 || (data[0] == 1 && data.Length < 7))
            {
                Damaged("a colour box is too short");
                return;
            }

            if (data[0] == 2)
            {
                byte[] profile = _reader.ReadPayload(box with { HeaderSize = box.HeaderSize + 3 });
                _colour = new Jp2Colour(Jp2ColourSpace.Icc, profile);
            }

            if (data[0] != 1)
                return;
            Jp2ColourSpace? space = BinaryPrimitives.ReadUInt32BigEndian(data[3..]) switch
            {
                12 => Jp2ColourSpace.Cmyk,
                14 => Jp2ColourSpace.Lab,
                16 => Jp2ColourSpace.Srgb,
                17 => Jp2ColourSpace.Gray,
                18 => Jp2ColourSpace.Sycc,
                24 => Jp2ColourSpace.Eycc,
                _ => null,
            };
            if (space is { } known)
                _colour = new Jp2Colour(known, Lab: known == Jp2ColourSpace.Lab ? ReadLabRange(box, data) : null);
        }

        private Jp2LabRange? ReadLabRange(IsoBox box, ReadOnlySpan<byte> data)
        {
            if (box.PayloadSize == LabColourBytes && data.Length == LabColourBytes)
                return new Jp2LabRange(
                    BinaryPrimitives.ReadUInt32BigEndian(data[7..]),
                    BinaryPrimitives.ReadUInt32BigEndian(data[11..]),
                    BinaryPrimitives.ReadUInt32BigEndian(data[15..]),
                    BinaryPrimitives.ReadUInt32BigEndian(data[19..]),
                    BinaryPrimitives.ReadUInt32BigEndian(data[23..]),
                    BinaryPrimitives.ReadUInt32BigEndian(data[27..])
                );
            if (box.PayloadSize != 7)
                Damaged("a CIELab colour box has the wrong size, so the default ranges hold");
            return null;
        }

        private void ReadDefinitions(IsoBox box)
        {
            if (_definitions is not null)
            {
                Damaged("a second channel definition box was left out");
                return;
            }

            byte[] data = _reader.ReadPayload(box);
            int count = data.Length < 2 ? 0 : BinaryPrimitives.ReadUInt16BigEndian(data);
            if (count == 0 || data.Length < 2 + 6 * count)
            {
                Damaged("the channel definition box is too short");
                return;
            }

            var definitions = new Jp2ChannelDefinition[count];
            var defined = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> entry = data.AsSpan(2 + 6 * i, 6);
                definitions[i] = new Jp2ChannelDefinition(
                    BinaryPrimitives.ReadUInt16BigEndian(entry),
                    BinaryPrimitives.ReadUInt16BigEndian(entry[2..]) switch
                    {
                        0 => Jp2ChannelKind.Colour,
                        1 => Jp2ChannelKind.Opacity,
                        2 => Jp2ChannelKind.PremultipliedOpacity,
                        _ => Jp2ChannelKind.Unspecified,
                    },
                    BinaryPrimitives.ReadUInt16BigEndian(entry[4..])
                );
                if (!defined.Add(definitions[i].Channel))
                {
                    Damaged("the channel definition box defines a channel twice");
                    return;
                }
            }

            _definitions = definitions;
        }

        private Jp2Palette ReadPalette(IsoBox box)
        {
            byte[] data = _reader.ReadPayload(box);
            int entries = data.Length < 3 ? 0 : BinaryPrimitives.ReadUInt16BigEndian(data);
            int count = data.Length < 3 ? 0 : data[2];
            if (entries is 0 or > 1024 || count == 0 || data.Length < 3 + count)
                throw new MalformedFileException($"The JP2 palette declares {entries} entries of {count} columns.");

            var columns = new CodestreamComponent[count];
            int entryBytes = 0;
            for (int c = 0; c < count; c++)
            {
                int depth = (data[3 + c] & 0x7F) + 1;
                if (depth > 31)
                    throw new UnsupportedFormatException($"A JP2 palette of {depth} bits is not supported.");
                columns[c] = new CodestreamComponent(1, 1, depth, (data[3 + c] & 0x80) != 0);
                entryBytes += (depth + 7) / 8;
            }

            if (data.Length - 3 - count < entries * entryBytes)
                throw new MalformedFileException(
                    $"The JP2 palette holds {data.Length - 3 - count} bytes where its entries need {entries * entryBytes}."
                );

            int[] values = AllocationHook.Allocate<int>((long)entries * count);
            int at = 3 + count;
            for (int i = 0; i < values.Length; i++)
            {
                CodestreamComponent column = columns[i % count];
                uint value = 0;
                for (int bytes = (column.Precision + 7) / 8; bytes > 0; bytes--)
                    value = value << 8 | data[at++];

                // The value stands in the low bits; a signed one is extended from its depth.
                int unused = 32 - column.Precision;
                values[i] = column.Signed ? (int)(value << unused) >> unused : (int)(value << unused >> unused);
            }

            return new Jp2Palette(entries, columns, values);
        }

        private Jp2ChannelSource[] ReadMapping(IsoBox box)
        {
            // A cdef box names channels in 16 bits.
            long count = box.PayloadSize / 4;
            if (count is 0 or > ushort.MaxValue)
                throw new MalformedFileException($"The JP2 component mapping declares {count} channels.");
            byte[] data = _reader.ReadPayload(box);
            var channels = new Jp2ChannelSource[count];
            for (int i = 0; i < channels.Length; i++)
            {
                ReadOnlySpan<byte> entry = data.AsSpan(4 * i, 4);
                if (entry[2] > 1)
                    throw new MalformedFileException($"The JP2 component mapping uses the unknown type {entry[2]}.");
                channels[i] = new Jp2ChannelSource(BinaryPrimitives.ReadUInt16BigEndian(entry), entry[2] == 1 ? entry[3] : null);
            }

            return channels;
        }

        private void ReadUuid(IsoBox box)
        {
            Span<byte> id = stackalloc byte[UuidBytes];
            if (box.PayloadSize < UuidBytes || source.ReadAt(box.PayloadOffset, id) < UuidBytes)
            {
                Damaged("a uuid box is shorter than its identifier");
                return;
            }

            IsoBox content = box with { HeaderSize = box.HeaderSize + UuidBytes };
            if (id.SequenceEqual(ExifId))
                _exif ??= ReadMetadata(SkipPrefix(content));
            else if (id.SequenceEqual(XmpId))
                _xmp ??= ReadMetadata(content);
        }

        // Some writers put the prefix of a JPEG file's EXIF segment before the block.
        private IsoBox SkipPrefix(IsoBox exif)
        {
            Span<byte> start = stackalloc byte[6];
            return
                exif.PayloadSize >= start.Length
                && source.ReadAt(exif.PayloadOffset, start) == start.Length
                && start.SequenceEqual("Exif\0\0"u8)
                ? exif with
                {
                    HeaderSize = exif.HeaderSize + start.Length,
                }
                : exif;
        }

        private byte[]? ReadMetadata(IsoBox content)
        {
            if (content.PayloadSize > 0)
                return _reader.ReadPayload(content);
            Damaged("a metadata box is empty");
            return null;
        }

        private void CheckPalette()
        {
            if (_channels is null)
            {
                if (_palette is not null)
                    Damaged("the palette has no component mapping and was left out");
                _palette = null;
                return;
            }

            if (_palette is null)
                throw new MalformedFileException("The JP2 component mapping stands without a palette.");
            foreach (Jp2ChannelSource channel in _channels)
                if (channel.Column >= _palette.Columns.Count)
                    throw new MalformedFileException(
                        $"The JP2 component mapping uses palette column {channel.Column} of {_palette.Columns.Count}."
                    );
        }

        private void Damaged(string what) => Warn(warnings, Jpeg2000Warnings.Damaged, $"The JP2 file is damaged: {what}.");
    }
}
