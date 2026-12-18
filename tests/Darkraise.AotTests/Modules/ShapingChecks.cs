using Darkraise.Imaging;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Shaping.OpenType;
using Darkraise.Text.Shaping.Shapers;
using Darkraise.Text.Unicode;

namespace Darkraise.AotTests.Modules;

internal static class ShapingChecks
{
    // A GSUB header: script 'latn' whose default language system lists feature 0, 'liga', of lookup 0.
    private static readonly byte[] Gsub =
    [
        0,
        1,
        0,
        0,
        0,
        10,
        0,
        30,
        0,
        44,
        0,
        1,
        (byte)'l',
        (byte)'a',
        (byte)'t',
        (byte)'n',
        0,
        8,
        0,
        4,
        0,
        0,
        0,
        0,
        0xFF,
        0xFF,
        0,
        1,
        0,
        0,
        0,
        1,
        (byte)'l',
        (byte)'i',
        (byte)'g',
        (byte)'a',
        0,
        8,
        0,
        0,
        0,
        1,
        0,
        0,
        0,
        1,
        0,
        4,
    ];

    // A GDEF header whose glyph classes make glyphs 5 to 7 marks.
    private static readonly byte[] Gdef = [0, 1, 0, 0, 0, 12, 0, 0, 0, 0, 0, 0, 0, 2, 0, 1, 0, 5, 0, 7, 0, 3];

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new("Text/Shaping", "text shapes to the font's glyphs, clusters merging marks, right to left reversed", Shape)
        );
        checks.Add(new("Text/Shaping/Shapers", "scripts and font script tags choose HarfBuzz's shapers", Shapers));
        checks.Add(new("Text/Shaping/OpenType", "layout and glyph definition headers read, a truncated one refused", Tables));
    }

    private static void Shape(CheckContext context)
    {
        FontFace face = FontFile.Load(FontSamples.TrueType).Faces[0];
        ShapingFont font = ShapingFont.Create(face.DefaultInstance);
        context.Require(face.CharacterMap!.TryGetGlyph('A', out ushort a), "the sample font maps no A");

        // A, B + U+0301 (one cluster: a mark continues it), a space, x.
        GlyphRun run = TextShaper.Shape(font, "AB\u0301 x", 0, 5, ShapingOptions.Default);
        int[] clusters = [.. run.Glyphs.ToArray().Select(g => g.Cluster)];
        context.Require(run.Glyphs.Span[0].GlyphId == a, $"A shaped to {run.Glyphs.Span[0].GlyphId}, not {a}");
        context.Require(clusters.SequenceEqual([0, 1, 1, 3, 4]), $"clusters {string.Join(' ', clusters)}");
        context.Require(run.Glyphs.Span[0].XAdvance == face.DefaultInstance.GetAdvanceWidth(a), "A's advance");

        GlyphRun rtl = TextShaper.Shape(font, "AB", 0, 2, new ShapingOptions { Direction = ShapingDirection.RightToLeft });
        int[] reversed = [.. rtl.Glyphs.ToArray().Select(g => g.Cluster)];
        context.Require(reversed.SequenceEqual([1, 0]), $"right-to-left clusters {string.Join(' ', reversed)}");
        context.Require(FontFeature.Parse("aalt[1:3]=2") == new FontFeature("aalt", 2, 1, 3), "aalt[1:3]=2");
    }

    private static void Shapers(CheckContext context)
    {
        uint dev2 = 0x64657632;
        context.Require(
            ShaperSelection.Categorize(UnicodeScript.Devanagari, ShapingDirection.LeftToRight, dev2) == ShaperKind.Indic,
            "dev2 Devanagari is not Indic"
        );
        context.Require(
            ShaperSelection.Categorize(UnicodeScript.Devanagari, ShapingDirection.LeftToRight, dev2 | '3') == ShaperKind.Use,
            "dev3 Devanagari is not the USE"
        );
        context.Require(
            ShaperSelection.Categorize(UnicodeScript.Arabic, ShapingDirection.RightToLeft, 0x44464C54) == ShaperKind.Arabic,
            "Arabic without a script tag is not Arabic"
        );
        context.Require(
            ShaperSelection.Categorize(UnicodeScript.Latin, ShapingDirection.LeftToRight, 0x6C61746E) == ShaperKind.Default,
            "Latin is not the default shaper"
        );
        context.Require(ShaperSelection.For(ShaperKind.Default).Name == "default", "no default shaper");
    }

    private static void Tables(CheckContext context)
    {
        SanitizeFunc gsubRoot = static (s, p) =>
            LayoutTable.Sanitize(s, p, SubstitutionLookups.Sanitize, SubstitutionLookups.Extension);
        ReadOnlyMemory<byte>? sane = Sanitizer.Run(Gsub, "GSUB", 16_384, gsubRoot, out _, CancellationToken.None);
        context.Require(sane is not null, "GSUB was dropped");
        LayoutTable gsub = LayoutTable.Create(new TableReader(sane!.Value, "GSUB"));
        context.Require(gsub.FindScriptIndex(0x6C61746E, out int script) && script == 0, "no latn script");
        int langSys = gsub.LangSysOffset(script, LayoutTable.NotFound);
        int feature = gsub.GetLangSysFeatureIndex(langSys, 0);
        context.Require(gsub.GetFeatureTag(feature) == 0x6C696761, "feature 0 is not liga");
        context.Require(gsub.GetFeatureLookupCount(gsub.FeatureOffset(feature)) == 1 && gsub.LookupCount == 1, "liga's lookups");
        ReadOnlyMemory<byte>? truncated = Sanitizer.Run(
            Gsub.AsMemory(0, 40),
            "GSUB",
            16_384,
            gsubRoot,
            out int repairs,
            CancellationToken.None
        );
        context.Require(truncated is null || repairs != 0, "a truncated GSUB was taken whole");

        GlyphDefinitionTable gdef = GlyphDefinitionTable.Create(new TableReader(Gdef, "GDEF"), Gsub.Length, 0);
        context.Require(gdef.HasGlyphClasses && gdef.GetGlyphProps(6) == 0x08 && gdef.GetGlyphProps(4) == 0, "GDEF classes");
    }
}
