// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-common.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

// The HB_DIRECTION_* macros and hb_script_get_horizontal_direction; 0 is HarfBuzz's HB_DIRECTION_INVALID.
internal static class Directions
{
    public const ShapingDirection Invalid = 0;

    public static bool IsValid(ShapingDirection direction) => ((int)direction & ~3) == 4;

    public static bool IsHorizontal(ShapingDirection direction) => ((int)direction & ~1) == 4;

    public static bool IsVertical(ShapingDirection direction) => ((int)direction & ~1) == 6;

    public static bool IsForward(ShapingDirection direction) => ((int)direction & ~2) == 4;

    public static bool IsBackward(ShapingDirection direction) => ((int)direction & ~2) == 5;

    public static ShapingDirection Reverse(ShapingDirection direction) => (ShapingDirection)((int)direction ^ 1);

    // Right to left for the right-to-left scripts, Invalid for those written either way, left to right for the rest.
    public static ShapingDirection HorizontalDirection(UnicodeScript script) =>
        OpenTypeTags.ToString((uint)script) switch
        {
            "Arab"
            or "Hebr"
            or "Syrc"
            or "Thaa"
            or "Cprt"
            or "Khar"
            or "Phnx"
            or "Nkoo"
            or "Lydi"
            or "Avst"
            or "Armi"
            or "Phli"
            or "Prti"
            or "Sarb"
            or "Orkh"
            or "Samr"
            or "Mand"
            or "Merc"
            or "Mero"
            or "Mani"
            or "Mend"
            or "Nbat"
            or "Narb"
            or "Palm"
            or "Phlp"
            or "Hatr"
            or "Adlm"
            or "Rohg"
            or "Sogo"
            or "Sogd"
            or "Elym"
            or "Chrs"
            or "Yezi"
            or "Ougr"
            or "Gara" => ShapingDirection.RightToLeft,
            // https://github.com/harfbuzz/harfbuzz/issues/1000
            "Hung" or "Ital" or "Runr" or "Tfng" => Invalid,
            _ => ShapingDirection.LeftToRight,
        };
}
