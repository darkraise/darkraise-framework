// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cff/cff1.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Cff;

// What the glyphs of one font dictionary share. A glyph's program gives its width as a difference from the nominal one,
// or not at all when it has the default one.
internal sealed record CffPrivateDict(double DefaultWidth, double NominalWidth, int? Subroutines)
{
    private const int SubroutinesOperator = 19;
    private const int DefaultWidthOperator = 20;
    private const int NominalWidthOperator = 21;
    private const int VariationListOperator = 22;

    // The list of the variation store a version 2 program blends with, unless it names another one.
    public int VariationList { get; private init; }

    public static CffPrivateDict Empty { get; } = new(0, 0, null);

    // `Subroutines` counts from the start of the dictionary itself.
    public static CffPrivateDict Parse(ReadOnlySpan<byte> data, bool isVersion2 = false)
    {
        CffPrivateDict dict = Empty;
        var reader = new CffDictReader(data, "Private DICT", isVersion2);
        while (reader.Read())
        {
            dict = reader.Operator switch
            {
                SubroutinesOperator => dict with { Subroutines = reader.ReadOffset(0, 1) },
                DefaultWidthOperator when reader.Operands.Length == 1 => dict with { DefaultWidth = reader.Operands[0] },
                NominalWidthOperator when reader.Operands.Length == 1 => dict with { NominalWidth = reader.Operands[0] },
                VariationListOperator when isVersion2 => dict with { VariationList = reader.ReadOffset(0, 1) },
                _ => dict,
            };
        }

        return dict;
    }
}
