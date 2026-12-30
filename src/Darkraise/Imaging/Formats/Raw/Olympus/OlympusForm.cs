// Origin: https://dechifro.org/dcraw/dcraw.c (apply_tiff)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Olympus;

/// <summary>How an ORF file stores its samples.</summary>
/// <param name="Bits">The bits of a sample.</param>
/// <param name="Packed">The layout of uncompressed samples, or null for the compressed ones.</param>
internal sealed record OlympusForm(int Bits, PackedLayout? Packed)
{
    /// <summary>
    /// Tells the form by the bits and the bytes of the first strip, since the files name no compression. A compressed picture is
    /// one strip, an uncompressed one of 16 bits many.
    /// </summary>
    /// <param name="tiff">The file.</param>
    /// <param name="raw">The directory of the picture.</param>
    /// <param name="width">The stored width.</param>
    /// <param name="height">The stored height, even.</param>
    /// <param name="validBits">The bits the maker note states for a sample, or 0.</param>
    /// <exception cref="UnsupportedFormatException">The form is none of the known ones.</exception>
    public static OlympusForm Find(VendorTiff tiff, TiffIfd raw, int width, int height, int validBits)
    {
        const int Interlaced = 2;
        const int WordBits = 16;
        long offset = tiff.Value(raw, 273);
        long bytes = Math.Min(tiff.Value(raw, 279), uint.MaxValue);
        long samples = (long)width * height;
        long bits = tiff.Value(raw, 258);
        if (tiff.Value(raw, 259) is not (0 or 1) and var compression)
            throw new UnsupportedFormatException($"Olympus raw samples of TIFF compression {compression} are not supported.");

        long rowBytes = width * 12L / 8;
        bool isGrouped = bytes * 5 == samples * 8;
        if (bits == 12 && tiff.Value(raw, 262) == Interlaced)
        {
            // All even rows, then, from the next multiple of 2,048 bytes on, the odd ones.
            const int Field = 2048;
            long even = (height + 1) / 2 * rowBytes;
            return new OlympusForm(
                12,
                new PackedLayout(offset, rowBytes, 12, 1) { OddRowsOffset = offset + (even + Field - 1) / Field * Field }
            );
        }

        if (isGrouped)
        {
            return new OlympusForm(
                12,
                new PackedLayout(offset, rowBytes * 16 / 15, 12, 3) { ByteAfterTenSamples = true, ColumnSwap = 1 }
            );
        }

        if (bits == 12)
            return new OlympusForm(12, new PackedLayout(offset, rowBytes, 12, bytes * 2 == samples * 3 ? 4 : 1));
        if (bits != WordBits)
            throw new UnsupportedFormatException($"Olympus raw samples of {bits} bits are not supported.");

        int valid = validBits is 10 or 14 ? validBits : 12;
        return bytes * 7 > samples
            ? new OlympusForm(valid, null)
            : new OlympusForm(
                valid,
                new PackedLayout(offset, width * 2L, valid, 1)
                {
                    IsWords = true,
                    BigEndianWords = !tiff.Reader.LittleEndian,
                    WordShift = WordBits - valid,
                }
            );
    }
}
