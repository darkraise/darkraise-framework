// Origin: https://www.libraw.org LibRaw/src/metadata/identify.cpp (identify), src/metadata/canon.cpp, fuji.cpp and kodak.cpp
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2008-2025 LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

internal static partial class LaterFacts
{
    static partial void LitPartCore(string make, string model, int width, int height, ref RectI? part)
    {
        part = make switch
        {
            // A K-1 stores a smaller picture in its APS-C mode; the K-3 Mark III's area is that of Adobe's DNG files.
            "Pentax" when height > 18 && IsLike("K-1") => new RectI(0, 18, width, height - 18),
            "Pentax" when (width, height) == (6304, 4224) && IsLike("K-3 Mark III") => new RectI(26, 34, 6224, 4160),
            "Samsung" when model == "EX2F" => new RectI(24, 16, 4040, 3029),

            // Behind twenty darker columns come six covered ones, which are all that dcraw leaves out.
            "Olympus" when width > 26 && model.ToUpperInvariant() is "TG-5" or "TG-6" or "TG-7" => new RectI(
                0,
                0,
                width - 26,
                height
            ),

            // The files state another lit part, which holds unlit columns and rows.
            "Fujifilm" => (width, height) switch
            {
                (4992, 3296) => new RectI(6, 0, 4934, 3296),
                (6336, 4182) => new RectI(0, 6, 6252, 4176),
                (6384, 4182) => new RectI(0, 6, 6246, 4170),
                (7872, 5196) => new RectI(0, 6, 7752, 5178),
                (8472, 6210) => new RectI(0, 0, 8280, 6208),
                (11808, 8754) => new RectI(0, 2, 11662, 8746),
                _ => null,
            },
            "Hasselblad" when width == 8384 => new RectI(48, 96, 8278, 6208),

            // The small picture of the full-frame cameras with an S, and the 61 megapixels of the ILCE-7RM4 and later.
            "Sony" when width == 2816 && model.StartsWith("ILCE-7S", StringComparison.Ordinal) || width == 9600 => new RectI(
                0,
                0,
                width - 32,
                height
            ),
            _ => null,
        };

        bool IsLike(string name) => model.StartsWith(name, StringComparison.OrdinalIgnoreCase);
    }

    // The PowerShot SX70 HS and the EOS R5 Mark II cropped to APS-C.
    static partial void CanonSensorCore(int width, int height, ref ushort[]? row) =>
        row = (width, height) switch
        {
            (5344, 3950) => [5344, 3950, 98, 18, 0, 0, 0, 24, 0, 0, 0],
            (5376, 3574) => [5376, 3574, 258, 162, 0, 0, 128, 2, 128, 0, 0],
            _ => null,
        };

    // By the count of the entry, and among those of one length by the version in the first one.
    static partial void CanonColorsCore(int count, int version, ref CanonColorLayout? layout) =>
        layout = count switch
        {
            582 => new CanonColorLayout(0x19, 0xA6),
            653 => new CanonColorLayout(0x22, 0x11E),
            796 => new CanonColorLayout(0x3F, 0xC4),
            674 or 692 or 702 or 1227 or 1250 or 1251 or 1337 or 1338 or 1346 => new CanonColorLayout(
                0x3F,
                version switch
                {
                    4 or 5 => 0x2B4,
                    6 or 7 => 0x2CB,
                    9 => 0x2CF,
                    _ => 0xE7,
                },
                SmallRaw: 0x4E
            ),
            1273 or 1275 => new CanonColorLayout(0x3F, 0x1DF, SmallRaw: 0x62),
            1312 or 1313 or 1316 or 1506 => new CanonColorLayout(0x3F, version == 11 ? 0x2D8 : 0x1F8, SmallRaw: 0x7B),
            1353 or 1560 or 1592 or 1602 => new CanonColorLayout(0x3F, version == 14 ? 0x22C : 0x30A, SmallRaw: 0x80),
            1816 or 1820 or 1824 => new CanonColorLayout(0x47, 0x318, 0x149),
            1770 or 2024 or 3656 => new CanonColorLayout(0x55, 0x326, 0x157),

            // The EOS R6 Mark III and R50 V: the length of older cameras with the places of the EOS R1, not known to LibRaw.
            3778 when version >= 64 => new CanonColorLayout(0x69, 0x290, 0x17F),
            3778 or 3973 => new CanonColorLayout(0x69, 0x27C, 0x16B),
            4528 => new CanonColorLayout(0x69, 0x290, 0x17F),
            5120 => new CanonColorLayout(0x47, version == -4 ? 0x14D : 0x108),
            _ => null,
        };

    // These cameras state red 1.11 times and blue 1.13 times as high as they are; the rule cuts to whole numbers.
    static partial void FujifilmGainsCore(string model, ref double[] gains)
    {
        if (model is "S2Pro" or "S20Pro" or "S5000" or "S7000" or "F700")
            gains = [Math.Truncate(gains[0] * 100 / 111), gains[1], Math.Truncate(gains[2] * 100 / 113)];
    }

    static partial void KodakCropCore(ref ReadOnlySpan<ushort> tags) => tags = [64062, 64063, 64049, 64050];

    // Whole numbers with green's answer as the unit.
    static partial void KodakGainsCore(double red, double green, double blue, ref double[]? gains) =>
        gains = [Math.Truncate(green * green / red), green, Math.Truncate(green * green / blue)];

    static partial void NikonWordWhiteCore(string model, ref int white)
    {
        if (model is "COOLPIX P7700" or "COOLPIX P7800")
            white = 65_504;
    }

    // Format 6 (Sv2) has both tables, as the IQ180's files show, but only its black level comes off.
    static partial void PhaseOneBlackTablesCore(int format, ref bool has) => has = format != 6;
}
