// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-hebrew.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_hebrew: the presentation forms with points for old fonts without GPOS marks, the meteg reordering,
// and GPOS only where the font's script is hebr.
internal sealed class HebrewShaper : ComplexShaper
{
    // HarfBuzz's modified combining classes of patah, qamats, sheva, hiriq and meteg, and the Unicode class below.
    private const int Ccc17 = 20;
    private const int Ccc18 = 21;
    private const int Ccc10 = 22;
    private const int Ccc14 = 23;
    private const int Ccc22 = 25;
    private const int Below = 220;

    // The forms with dagesh of U+05D0..05EA; 0 where none is encoded.
    private static readonly int[] DageshForms =
    [
        0xFB30, // ALEF
        0xFB31, // BET
        0xFB32, // GIMEL
        0xFB33, // DALET
        0xFB34, // HE
        0xFB35, // VAV
        0xFB36, // ZAYIN
        0x0000, // HET
        0xFB38, // TET
        0xFB39, // YOD
        0xFB3A, // FINAL KAF
        0xFB3B, // KAF
        0xFB3C, // LAMED
        0x0000, // FINAL MEM
        0xFB3E, // MEM
        0x0000, // FINAL NUN
        0xFB40, // NUN
        0xFB41, // SAMEKH
        0x0000, // AYIN
        0xFB43, // FINAL PE
        0xFB44, // PE
        0x0000, // FINAL TSADI
        0xFB46, // TSADI
        0xFB47, // QOF
        0xFB48, // RESH
        0xFB49, // SHIN
        0xFB4A, // TAV
    ];

    public static HebrewShaper Instance { get; } = new();

    private HebrewShaper() { }

    public override string Name => "hebrew";

    public override bool HasReorderMarks => true;

    // https://github.com/harfbuzz/harfbuzz/issues/347#issuecomment-267838368
    public override uint GposTag => ShapePlan.Tag("hebr");

    // compose_hebrew: the presentation forms Unicode excludes from composition, wanted by fonts without GPOS marks.
    public override bool Compose(Normalizer.Context c, int a, int b, out int ab)
    {
        bool found = UnicodeProperties.TryCompose(a, b, out ab);
        if (found || c.Plan.HasGposMark)
        {
            return found;
        }

        ab = (b, a) switch
        {
            (0x05B4, 0x05D9) => 0xFB1D, // HIRIQ: YOD
            (0x05B7, 0x05F2) => 0xFB1F, // PATAH: YIDDISH YOD YOD
            (0x05B7, 0x05D0) => 0xFB2E, // PATAH: ALEF
            (0x05B8, 0x05D0) => 0xFB2F, // QAMATS: ALEF
            (0x05B9, 0x05D5) => 0xFB4B, // HOLAM: VAV
            (0x05BC, >= 0x05D0 and <= 0x05EA) => DageshForms[a - 0x05D0], // DAGESH
            (0x05BC, 0xFB2A) => 0xFB2C, // DAGESH: SHIN WITH SHIN DOT
            (0x05BC, 0xFB2B) => 0xFB2D, // DAGESH: SHIN WITH SIN DOT
            (0x05BF, 0x05D1) => 0xFB4C, // RAFE: BET
            (0x05BF, 0x05DB) => 0xFB4D, // RAFE: KAF
            (0x05BF, 0x05E4) => 0xFB4E, // RAFE: PE
            (0x05C1, 0x05E9) => 0xFB2A, // SHIN DOT: SHIN
            (0x05C1, 0xFB49) => 0xFB2C, // SHIN DOT: SHIN WITH DAGESH
            (0x05C2, 0x05E9) => 0xFB2B, // SIN DOT: SHIN
            (0x05C2, 0xFB49) => 0xFB2D, // SIN DOT: SHIN WITH DAGESH
            _ => 0,
        };
        return ab != 0;
    }

    // reorder_marks_hebrew: patah or qamats, then sheva or hiriq, then meteg or a below mark: the last two swap, once.
    public override void ReorderMarks(ShapePlan plan, ShapingBuffer buffer, int start, int end)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = start + 2; i < end; i++)
        {
            int c0 = UnicodeProps.GetModifiedCombiningClass(info[i - 2]);
            int c1 = UnicodeProps.GetModifiedCombiningClass(info[i - 1]);
            int c2 = UnicodeProps.GetModifiedCombiningClass(info[i]);

            if (c0 is Ccc17 or Ccc18 && c1 is Ccc10 or Ccc14 && c2 is Ccc22 or Below)
            {
                buffer.MergeClusters(i - 1, i + 1);
                (info[i - 1], info[i]) = (info[i], info[i - 1]);
                break;
            }
        }
    }
}
