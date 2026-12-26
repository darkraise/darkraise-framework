// Origin: https://dechifro.org/dcraw/dcraw.c (parse_minolta, identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>Reads Minolta's MRW files: blocks of a name and a length, then the samples up to the end of the file.</summary>
internal sealed class MinoltaMrwReader : IRawFormatReader
{
    private const int Bits = 12;

    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.MinoltaMrw];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) => Color(Blocks.Read(source, context));

    public SizeI ReadSize(IByteSource source, RawDecodeContext context) =>
        Picture(Blocks.Read(source, context)).Size(context.Limits);

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        Blocks blocks = Blocks.Read(source, context);
        VendorPicture picture = Picture(blocks);
        PackedLayout layout = blocks.Storage switch
        {
            Blocks.Packed => new PackedLayout(blocks.DataOffset, ((long)blocks.Width * Bits + 7) / 8, Bits, 1),
            Blocks.Words => new PackedLayout(blocks.DataOffset, blocks.Width * 2L, Bits, 1)
            {
                IsWords = true,
                BigEndianWords = true,
            },
            var other => throw new UnsupportedFormatException($"Minolta raw samples stored by method {other} are not supported."),
        };
        return picture.Decode(source, layout, context);
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context)
    {
        VendorTiff tiff = Blocks.Read(source, context).Tiff;
        return NotePreview(source, tiff) is { } preview ? [.. tiff.Previews(), preview] : tiff.Previews();
    }

    // The later cameras state the stream's place in the note, the first ones have the stream itself there.
    private static RawPreview? NotePreview(IByteSource source, VendorTiff tiff)
    {
        const ushort Stream = 0x81;
        const ushort StreamOffset = 0x88;
        const ushort StreamLength = 0x89;
        if (tiff.OpenMakerNote() is not { } note)
            return null;

        (long offset, long length) = note.Locate(Stream);
        if (
            length == 0
            && note.Integers(StreamOffset) is [> 0 and var start]
            && note.Integers(StreamLength) is [> 0 and var bytes]
        )
            (offset, length) = (start <= source.Length ? note.Base + start : source.Length, bytes);
        using var restored = new JpegStartSource(source, offset);
        return VendorPreviews.Find(restored, offset, (ulong)length, tiff.Orientation) is { } preview
            ? preview with
            {
                HasLostStart = true,
            }
            : null;
    }

    private static bool IsA200(string model) => model == "DiMAGE A200";

    // The table lists the two reflex cameras as DYNAX 5 and 7. Japan's names are ALPHA SWEET DIGITAL and ALPHA-7 DIGITAL.
    private static string TableName(string model)
    {
        foreach (string name in (ReadOnlySpan<string>)["ALPHA", "MAXXUM"])
        {
            if (!model.StartsWith(name, StringComparison.OrdinalIgnoreCase) || model.AsSpan(name.Length) is not [' ' or '-', ..])
                continue;

            string own = model[(name.Length + 1)..];
            return own.StartsWith("SWEET", StringComparison.OrdinalIgnoreCase) ? "DYNAX 5D" : "DYNAX " + own;
        }

        return model;
    }

    private static RawCameraColor Color(Blocks blocks)
    {
        (string make, string model) = (blocks.Tiff.Make, blocks.Tiff.Model);
        double[] gains =
            blocks.Gains is not [var first, var second, var third, var fourth] ? []
            : IsA200(model) ? [third, fourth, second]
            : [first, second, fourth];
        return VendorFacts.Color(make, TableName(model), gains) with { Model = model };
    }

    private static VendorPicture Picture(Blocks blocks)
    {
        (string make, string model) = (blocks.Tiff.Make, blocks.Tiff.Model);
        var whole = new RectI(0, 0, blocks.Width, blocks.Height);
        var facts = new RawFrameFacts
        {
            Mosaic = IsA200(model) ? BayerPlaces.Gbrg : BayerPlaces.Rggb,
            ActiveArea = whole,
            Crop = whole,
            Levels = VendorFacts.Levels(make, TableName(model), new FileLevels { Bits = Bits }),
            Color = Color(blocks),
            Orientation = blocks.Tiff.Orientation,
        };
        return new VendorPicture(blocks.Width, blocks.Height, facts);
    }

    /// <summary>The blocks of an MRW that say something of the picture.</summary>
    private sealed record Blocks(VendorTiff Tiff, int Width, int Height, int Storage, ushort[] Gains, long DataOffset)
    {
        public const int Words = 0x52;
        public const int Packed = 0x59;

        private const int HeadBytes = 8;
        private const int MaxBlocks = 64;
        private const int PictureBytes = 19;
        private const int GainsAt = 4;
        private const int GainsBytes = GainsAt + 4 * sizeof(ushort);

        public static Blocks Read(IByteSource source, RawDecodeContext context)
        {
            Span<byte> head = stackalloc byte[HeadBytes];
            Span<byte> picture = stackalloc byte[PictureBytes];
            Span<byte> stated = stackalloc byte[GainsBytes];
            Fill(source, 0, head);
            long data = HeadBytes + (long)BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
            ushort[] gains = [];
            VendorTiff? tiff = null;
            bool hasPicture = false;
            long at = HeadBytes;
            for (int block = 0; block < MaxBlocks && at < data; block++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                Fill(source, at, head);
                long length = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
                long value = at + HeadBytes;
                if (head.StartsWith("\0PRD"u8))
                {
                    Fill(source, value, picture);
                    hasPicture = true;
                }
                else if (head.StartsWith("\0WBG"u8))
                {
                    Fill(source, value, stated);
                    gains = new ushort[4];
                    for (int i = 0; i < gains.Length; i++)
                        gains[i] = BinaryPrimitives.ReadUInt16BigEndian(stated[(GainsAt + i * sizeof(ushort))..]);
                }
                else if (head.StartsWith("\0TTW"u8))
                {
                    tiff = VendorTiff.Open(source, value, context);
                }

                at = value + length;
            }

            if (!hasPicture || tiff is null)
                throw new MalformedFileException("The Minolta file states no picture size or no camera.");

            const int SizeAt = 8;
            const int StorageAt = 18;
            int height = BinaryPrimitives.ReadUInt16BigEndian(picture[SizeAt..]);
            int width = BinaryPrimitives.ReadUInt16BigEndian(picture[(SizeAt + sizeof(ushort))..]);
            return width == 0 || height == 0
                ? throw new MalformedFileException($"The Minolta file states a picture of {width}x{height}.")
                : new Blocks(tiff, width, height, picture[StorageAt], gains, data);
        }

        private static void Fill(IByteSource source, long offset, Span<byte> bytes)
        {
            if (source.ReadAt(offset, bytes) != bytes.Length)
                throw new MalformedFileException($"The Minolta file ends inside its block at {offset}.");
        }
    }
}
