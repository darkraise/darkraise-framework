// Origin: https://dechifro.org/dcraw/dcraw.c (parse_minolta)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>
/// What the DSLR-A100 states of its picture, in the form of Minolta's files: no directory describes the picture, and the entry
/// for one holds the samples' offset.
/// </summary>
/// <param name="Width">The stored columns, one fewer than the samples have.</param>
/// <param name="Height">The stored rows.</param>
/// <param name="Offset">The first byte of the samples.</param>
/// <param name="Gains">Red, green and blue in some scale, or empty.</param>
internal readonly record struct SonyMinolta(int Width, int Height, long Offset, double[] Gains)
{
    /// <summary>The model whose files have this form.</summary>
    public const string Model = "DSLR-A100";

    /// <exception cref="MalformedFileException">The file does not state its picture's size or place.</exception>
    public static SonyMinolta Read(IByteSource source, VendorTiff tiff)
    {
        const ushort Samples = 330;
        const int HeaderBytes = 8;
        const int MostParts = 64;
        TiffIfd directory = tiff.Directories[0];
        if (
            tiff.Values(directory, Samples) is not [var offset]
            || offset >= (ulong)source.Length
            || SonyPrivate.OffsetOf(tiff, directory) is not { } block
        )
        {
            throw Damaged();
        }

        long at = block;
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (source.ReadAt(at, header) < header.Length || !header.StartsWith("\0MRI"u8))
            throw Damaged();

        long end = at + HeaderBytes + BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        at += HeaderBytes;
        Span<byte> part = stackalloc byte[12];
        (int width, int height) = (0, 0);
        double[] gains = [];
        for (int i = 0; i < MostParts && at < end && source.ReadAt(at, header) == header.Length; i++)
        {
            at += HeaderBytes;
            long length = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            bool isWhole = length >= part.Length && source.ReadAt(at, part) == part.Length;
            if (isWhole && header.StartsWith("\0PRD"u8))
                (height, width) = (Read(part, 4), Read(part, 5));
            else if (isWhole && header.StartsWith("\0WBG"u8))
                gains = [Read(part, 2), Read(part, 3), Read(part, 5)];
            at += length;
        }

        return width == 0 || height == 0 ? throw Damaged() : new SonyMinolta(width, height, (long)offset, gains);
    }

    private static int Read(ReadOnlySpan<byte> part, int index) =>
        BinaryPrimitives.ReadUInt16LittleEndian(part[(index * sizeof(ushort))..]);

    private static MalformedFileException Damaged() => new($"The {Model}'s file does not say where its raw picture is.");
}
