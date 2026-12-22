// Origin: https://github.com/google/woff2/blob/v1.0.3/src/woff2_dec.cc
// Version: woff2 1.0.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// A table as the directory names it. One that is transformed takes `StoredLength` bytes of the unpacked stream in a form
// of its own, and `Length` is what the packer says it had in the font.
internal readonly record struct Woff2Table(uint Tag, uint Length, uint StoredLength, bool IsTransformed);

// One font of the file: its signature and the places of its tables in the directory.
internal sealed record Woff2Face(uint Flavor, int[] Tables);

// The header and the directories of a WOFF2 file, and where its one compressed stream lies. The stream holds the tables
// in the directory's order.
internal sealed record Woff2Directory(
    Woff2Table[] Tables,
    Woff2Face[] Faces,
    uint CollectionVersion,
    long StreamOffset,
    uint StreamLength
)
{
    private const int HeaderBytes = 48;

    // A table's flags and its length, at least.
    private const int LeastTableBytes = 2;

    // In the flags of a table that names its tag itself.
    private const int TagFollows = 63;

    private const string Structure = "WOFF2 table directory";

    // The tags the flags can name by number.
    private static ReadOnlySpan<byte> KnownTags =>
        "cmapheadhheahmtxmaxpnameOS/2postcvt fpgmglyflocaprepCFF VORGEBDT"u8
        + "EBLCgasphdmxkernLTSHPCLTVDMXvheavmtxBASEGDEFGPOSGSUBEBSCJSTFMATH"u8
        + "CBDTCBLCCOLRCPALSVG sbixacntavarbdatblocbslncvarfdscfeatfmtxfvar"u8
        + "gvarhstyjustlcarmortmorxopbdproptrakZapfSilfGlatGlocFeatSill"u8;

    public bool IsCollection => CollectionVersion != 0;

    public static Woff2Directory Read(FontBytes file, FontLimits limits)
    {
        var header = new FontReader(file.Read(0, HeaderBytes, "WOFF2 header").Span, "WOFF2 header");
        header.Skip(4);
        uint flavor = header.ReadUInt32();
        uint length = header.ReadUInt32();
        int count = header.ReadUInt16();
        // The reserved field and the size of the font that was packed, which the format says not to rely on.
        header.Skip(6);
        uint streamLength = header.ReadUInt32();
        header.Skip(4);
        (uint Offset, uint Length) metadata = (header.ReadUInt32(), header.ReadUInt32());
        header.Skip(4);
        (uint Offset, uint Length) privateData = (header.ReadUInt32(), header.ReadUInt32());
        if (flavor != SfntTag.Collection && !SfntTag.IsFace(flavor))
        {
            throw new UnsupportedFormatException($"The WOFF2 font holds a font with the signature 0x{flavor:X8}.");
        }

        // What the other blocks leave of the file holds the directories and at most three bytes of padding per block.
        long rest = file.Length - HeaderBytes - streamLength - metadata.Length - privateData.Length;
        if (length != file.Length || count == 0 || rest < 0)
        {
            throw new MalformedFileException(
                $"The WOFF2 header declares {length} bytes, {count} tables and a stream of {streamLength} bytes in a "
                    + $"{file.Length}-byte font."
            );
        }

        var reader = new FontReader(file.Read(HeaderBytes, rest, Structure).Span, Structure);
        if (flavor != SfntTag.Collection)
        {
            CheckTableCount(count, limits);
        }
        else if (count > (long)limits.MaxFaces * limits.MaxTables)
        {
            throw new ImageLimitExceededException(
                $"The font collection has {count} tables; the limit is {limits.MaxFaces} faces of {limits.MaxTables}."
            );
        }

        Woff2Table[] tables = ReadTables(ref reader, count);
        uint version = 0;
        Woff2Face[] faces;
        if (flavor == SfntTag.Collection)
        {
            version = reader.ReadUInt32();
            faces = ReadFaces(ref reader, version, tables, limits);
        }
        else
        {
            faces = [new Woff2Face(flavor, [.. Enumerable.Range(0, count)])];
        }

        long streamOffset = HeaderBytes + reader.Position;
        // The stream is padded even when nothing follows it.
        long end = WoffLayout.Padded(streamOffset + streamLength);
        WoffLayout.CheckLastBlocks(file.Length, end, metadata, privateData);
        return new Woff2Directory(tables, faces, version, streamOffset, streamLength);
    }

    // A number from 0 to 65535, short for the small ones.
    public static int Read255UInt16(ref FontReader reader)
    {
        const int leastOfTwoBytes = 253;
        int code = reader.ReadByte();
        return code switch
        {
            253 => reader.ReadUInt16(),
            254 => reader.ReadByte() + (2 * leastOfTwoBytes),
            255 => reader.ReadByte() + leastOfTwoBytes,
            _ => code,
        };
    }

    private static Woff2Table[] ReadTables(ref FontReader reader, int count)
    {
        if (count > reader.Remaining / LeastTableBytes)
        {
            throw new MalformedFileException($"The WOFF2 font declares {count} tables in {reader.Remaining} bytes.");
        }

        Woff2Table[] tables = AllocationHook.Allocate<Woff2Table>(count);
        for (int i = 0; i < tables.Length; i++)
        {
            int flags = reader.ReadByte();
            int known = flags & 0x3F;
            uint tag = known == TagFollows ? reader.ReadUInt32() : BinaryPrimitives.ReadUInt32BigEndian(KnownTags[(4 * known)..]);
            bool isTransformed = IsTransformed(tag, flags >> 6);
            uint length = ReadBase128(ref reader);
            uint storedLength = isTransformed ? ReadBase128(ref reader) : length;
            if (tag == SfntTag.Loca && isTransformed && storedLength != 0)
            {
                throw new MalformedFileException($"The WOFF2 font's transformed loca table has {storedLength} bytes, not 0.");
            }

            tables[i] = new Woff2Table(tag, length, storedLength, isTransformed);
        }

        return tables;
    }

    // The outlines and their places are transformed in version 0 and as they were in version 3; the advances are
    // transformed in version 1, and every other table only has a version 0, as it was.
    private static bool IsTransformed(uint tag, int version) =>
        (tag, version) switch
        {
            (SfntTag.Glyf or SfntTag.Loca, 0) => true,
            (SfntTag.Glyf or SfntTag.Loca, 3) => false,
            (SfntTag.Hmtx, 1) => true,
            (not (SfntTag.Glyf or SfntTag.Loca), 0) => false,
            _ => throw new MalformedFileException(
                $"The WOFF2 font's {SfntTag.ToText(tag)} table has the unknown transformation {version}."
            ),
        };

    private static Woff2Face[] ReadFaces(ref FontReader reader, uint version, Woff2Table[] tables, FontLimits limits)
    {
        if (version is not (0x00010000 or 0x00020000))
        {
            throw new UnsupportedFormatException(
                $"The font collection has version 0x{version:X8}; versions 1.0 and 2.0 are read."
            );
        }

        int count = Read255UInt16(ref reader);
        if (count == 0)
        {
            throw new MalformedFileException("The font collection holds no face.");
        }

        if (count > limits.MaxFaces)
        {
            throw new ImageLimitExceededException($"The font collection holds {count} faces; the limit is {limits.MaxFaces}.");
        }

        var faces = new Woff2Face[count];
        for (int i = 0; i < faces.Length; i++)
        {
            int held = Read255UInt16(ref reader);
            CheckTableCount(held, limits);
            uint flavor = reader.ReadUInt32();
            if (!SfntTag.IsFace(flavor) || held > reader.Remaining)
            {
                throw new MalformedFileException(
                    $"Face {i} of the collection has the signature 0x{flavor:X8} and {held} tables in {reader.Remaining} bytes."
                );
            }

            int[] places = AllocationHook.Allocate<int>(held);
            for (int j = 0; j < places.Length; j++)
            {
                places[j] = Read255UInt16(ref reader);
                if (places[j] >= tables.Length)
                {
                    throw new MalformedFileException(
                        $"Face {i} of the collection names table {places[j]} of the {tables.Length} there are."
                    );
                }
            }

            faces[i] = new Woff2Face(flavor, places);
        }

        return faces;
    }

    private static void CheckTableCount(int count, FontLimits limits)
    {
        if (count > limits.MaxTables)
        {
            throw new ImageLimitExceededException($"The WOFF2 font has {count} tables; the limit is {limits.MaxTables}.");
        }
    }

    // Seven bits per byte, the highest first, each byte but the last with its top bit set.
    private static uint ReadBase128(ref FontReader reader)
    {
        uint value = 0;
        for (int i = 0; i < 5; i++)
        {
            byte code = reader.ReadByte();
            if ((i == 0 && code == 0x80) || (value & 0xFE000000) != 0)
            {
                break;
            }

            value = (value << 7) | (code & 0x7Fu);
            if ((code & 0x80) == 0)
            {
                return value;
            }
        }

        throw new MalformedFileException("The WOFF2 table directory holds a length that starts with zeros or passes 32 bits.");
    }
}
