// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// The shapers of HarfBuzz's master list that a script can be sent to.
internal enum ShaperKind
{
    Default,
    Arabic,
    Hangul,
    Hebrew,
    Indic,
    Khmer,
    Myanmar,
    MyanmarZawgyi,
    Thai,
    Use,
}

// hb_ot_shaper_categorize: the shaper for a script, its direction and the GSUB script tag the font was found to have.
internal static class ShaperSelection
{
    private const uint Dflt = OpenTypeTags.DefaultScript;
    private const uint Latn = OpenTypeTags.LatinScript;
    private const uint Mymr = 0x6D796D72;
    private const uint MyanmarZawgyi = 0x51616167; // Qaag

    private static readonly HashSet<uint> UseScripts =
    [
        .. (
            "Tibt Mong Sinh Buhd Hano Tglg Tagb Limb Tale Bugi Khar Sylo Tfng Bali Nkoo Phag Cham Kali Lepc Rjng Saur Sund "
            + "Egyp Java Kthi Mtei Lana Tavt Batk Brah Mand Cakm Plrd Shrd Takr Dupl Gran Khoj Sind Mahj Mani Modi Hmng Phlp "
            + "Sidd Tirh Ahom Mult Adlm Bhks Marc Newa Gonm Soyo Zanb Dogr Gong Rohg Maka Medf Sogo Sogd Elym Nand Hmnp Wcho "
            + "Chrs Diak Kits Yezi Cpmn Ougr Tnsa Toto Vith Kawi Nagm Gara Gukh Krai Onao Sunu Todr Tutg"
        )
            .Split(' ')
            .Select(name => OpenTypeTags.FromString(name)),
    ];

    public static ShaperKind Categorize(UnicodeScript script, ShapingDirection direction, uint gsubScript)
    {
        switch (script)
        {
            case UnicodeScript.Arabic:
            case UnicodeScript.Syriac:
                // Arabic takes the Arabic shaper even without an OpenType script tag, for its fallback shaping, but
                // only horizontally.
                return (gsubScript != Dflt || script == UnicodeScript.Arabic) && Directions.IsHorizontal(direction)
                    ? ShaperKind.Arabic
                    : ShaperKind.Default;
            case UnicodeScript.Thai:
            case UnicodeScript.Lao:
                return ShaperKind.Thai;
            case UnicodeScript.Hangul:
                return ShaperKind.Hangul;
            case UnicodeScript.Hebrew:
                return ShaperKind.Hebrew;
            case UnicodeScript.Bengali:
            case UnicodeScript.Devanagari:
            case UnicodeScript.Gujarati:
            case UnicodeScript.Gurmukhi:
            case UnicodeScript.Kannada:
            case UnicodeScript.Malayalam:
            case UnicodeScript.Oriya:
            case UnicodeScript.Tamil:
            case UnicodeScript.Telugu:
                // A font designed for 'DFLT' (or one where 'latn' was picked arbitrarily) takes the default shaper; an
                // indy3 tag the USE.
                if (gsubScript is Dflt or Latn)
                {
                    return ShaperKind.Default;
                }

                return (gsubScript & 0xFF) == '3' ? ShaperKind.Use : ShaperKind.Indic;
            case UnicodeScript.Khmer:
                return ShaperKind.Khmer;
            case UnicodeScript.Myanmar:
                // 'mymr' is the tag from before the Myanmar shaping specification.
                return gsubScript is Dflt or Latn or Mymr ? ShaperKind.Default : ShaperKind.Myanmar;
        }

        if ((uint)script == MyanmarZawgyi)
        {
            return ShaperKind.MyanmarZawgyi;
        }

        if (UseScripts.Contains((uint)script))
        {
            return gsubScript is Dflt or Latn ? ShaperKind.Default : ShaperKind.Use;
        }

        return ShaperKind.Default;
    }

    // The shaper object for a kind.
    public static ComplexShaper For(ShaperKind kind) =>
        kind switch
        {
            ShaperKind.Arabic => ArabicShaper.Instance,
            ShaperKind.Hangul => HangulShaper.Instance,
            ShaperKind.Hebrew => HebrewShaper.Instance,
            ShaperKind.Indic => IndicShaper.Instance,
            ShaperKind.Khmer => KhmerShaper.Instance,
            ShaperKind.Myanmar => MyanmarShaper.Instance,
            ShaperKind.MyanmarZawgyi => MyanmarZawgyiShaper.Instance,
            ShaperKind.Thai => ThaiShaper.Instance,
            ShaperKind.Use => UseShaper.Instance,
            _ => DefaultShaper.Instance,
        };
}
