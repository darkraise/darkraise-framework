// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote, identify)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>The levels a Nikon maker note states.</summary>
internal static class NikonLevels
{
    /// <summary>The entry of the COOLPIX cameras' NRW files with their balances and their black level.</summary>
    public const ushort Coolpix = 0x14;

    private const int LowDepth = 12;
    private const int HighDepth = 14;

    /// <param name="note">The maker note, or null.</param>
    /// <param name="model">The model without the maker's name.</param>
    /// <param name="bits">The bits of a stored sample.</param>
    public static FileLevels Read(MakerNote? note, string model, int bits)
    {
        // The table has the D600's and D5100's white level in 14 bits; the same cameras write 12.
        const int LowWhite = (1 << LowDepth) - 1;
        const int CoolpixWordWhite = 0xFFE0;
        // dcraw's level of these cameras in 12 bits.
        const int CoolpixWordBlack = 200 << 4;
        bool isCoolpix = model.StartsWith("COOLPIX", StringComparison.Ordinal);
        bool isTableTooHigh =
            bits == LowDepth && CameraTable.TryFind(NikonReader.Make, model, out CameraEntry camera) && camera.White > LowWhite;
        int[] black = note is null ? [] : Black(note, isCoolpix, bits);
        // The table has their levels in 12 bits.
        bool isTableTooLow = bits == 16 && HasLevelsOfWholeWords(model);
        if (isTableTooLow && !black.AsSpan().ContainsAnyExcept(0))
            black = [CoolpixWordBlack, CoolpixWordBlack, CoolpixWordBlack, CoolpixWordBlack];
        return new FileLevels
        {
            Bits = bits,
            Black = black,
            White = bits == 16 && isCoolpix ? CoolpixWordWhite : 0,
            DecodedWhite =
                isTableTooHigh ? LowWhite
                : isTableTooLow ? CoolpixWordWhite
                : 0,
        };
    }

    /// <summary>Whether the camera stores 12 bits in the high ones of a word and counts its levels in the whole word.</summary>
    public static bool HasLevelsOfWholeWords(string model) => model is "COOLPIX P7700" or "COOLPIX P7800";

    /// <summary>Whether the entry <see cref="Coolpix"/> has the first of its forms, which has no black level.</summary>
    public static bool IsFirstCoolpixForm(ReadOnlySpan<byte> entry) => entry.StartsWith("NRW 0100"u8);

    private static int[] Black(MakerNote note, bool isCoolpix, int bits)
    {
        // Four levels by their place in the pattern, in 14 bits whatever the samples have.
        const ushort Levels = 0x3D;
        const int CoolpixPlace = 32;
        long[] levels = note.Integers(Levels);
        if (levels.Length == 4 && !levels.AsSpan().ContainsAnyExceptInRange(0, ushort.MaxValue))
            return Array.ConvertAll(levels, level => (int)level >> (isCoolpix || bits > HighDepth ? 0 : HighDepth - bits));

        ReadOnlySpan<byte> entry = note.Bytes(Coolpix);
        if (!entry.StartsWith("NRW "u8) || IsFirstCoolpixForm(entry) || entry.Length < CoolpixPlace + sizeof(ushort))
            return [];

        entry = entry[CoolpixPlace..];
        int black = note.LittleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(entry)
            : BinaryPrimitives.ReadUInt16BigEndian(entry);
        return [black, black, black, black];
    }
}
