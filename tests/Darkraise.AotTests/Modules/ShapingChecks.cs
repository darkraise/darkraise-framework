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
            new(
                "Text/Shaping",
                "text shapes to the font's glyphs, clusters merging marks, right to left reversed, and lays out into lines",
                Shape
            )
        );
        checks.Add(
            new("Text/Shaping/Shapers", "scripts and font script tags choose HarfBuzz's shapers, and Arabic text shapes", Shapers)
        );
        checks.Add(
            new(
                "Text/Shaping/OpenType",
                "layout and glyph definition headers read, a truncated one refused, GPOS checked and marks attached",
                Tables
            )
        );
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

        // Two paragraphs laid out: one line each when nothing wraps, every line at least one cluster when nothing fits.
        const string text = "AB\u0301 x\u2029A";
        var fallback = new FontFallback([font]);
        context.Require(fallback.SelectFont("A") == 0 && fallback.SelectFont("\u200B") == -1, "fallback font choice");
        TextBlock block = TextBlock.Create(text, [new TextStyleRun(0, text.Length, fallback, 12, [], null)], BidiDirection.Auto);
        IReadOnlyList<TextLine> lines = block.BreakLines(float.PositiveInfinity);
        context.Require(
            lines.Count == 2 && lines[0].Length == 6 && lines[0].Runs.Sum(r => r.Run.Glyphs.Length) == 5,
            $"{lines.Count} unwrapped lines"
        );
        IReadOnlyList<TextLine> narrow = block.BreakLines(0);
        context.Require(
            narrow.All(line => line.Length > 0) && narrow.Sum(line => line.Length) == text.Length && narrow.Count > 2,
            $"{narrow.Count} lines at width 0"
        );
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
        foreach (ShaperKind kind in Enum.GetValues<ShaperKind>())
        {
            context.Require(kind == ShaperKind.Default || ShaperSelection.For(kind).Name != "default", $"no {kind} shaper");
        }

        // BEH BEH ALEF: the joining machine and, for a font without Arabic forms, the presentation-form fallback run.
        ShapingFont font = ShapingFont.Create(FontFile.Load(FontSamples.TrueType).Faces[0].DefaultInstance);
        GlyphRun run = TextShaper.Shape(font, "\u0628\u0628\u0627", 0, 3, ShapingOptions.Default);
        int[] clusters = [.. run.Glyphs.ToArray().Select(g => g.Cluster)];
        context.Require(run.Direction == ShapingDirection.RightToLeft, "Arabic text is not right to left");
        context.Require(clusters.SequenceEqual([2, 1, 0]), $"Arabic clusters {string.Join(' ', clusters)}");

        // KO KAI SARA AM: SARA AM decomposes into NIKHAHIT and SARA AA, merged into the consonant's cluster.
        GlyphRun thai = TextShaper.Shape(font, "\u0E01\u0E33", 0, 2, ShapingOptions.Default);
        int[] thaiClusters = [.. thai.Glyphs.ToArray().Select(g => g.Cluster)];
        context.Require(thaiClusters.SequenceEqual([0, 0, 0]), $"Thai clusters {string.Join(' ', thaiClusters)}");

        // A Hangul L,V pair the font cannot compose stays two jamo in one cluster.
        GlyphRun hangul = TextShaper.Shape(font, "\u1100\u1161", 0, 2, ShapingOptions.Default);
        int[] hangulClusters = [.. hangul.Glyphs.ToArray().Select(g => g.Cluster)];
        context.Require(hangulClusters.SequenceEqual([0, 0]), $"Hangul clusters {string.Join(' ', hangulClusters)}");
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

        SanitizeFunc gposRoot = static (s, p) =>
            LayoutTable.Sanitize(s, p, PositioningLookups.Sanitize, PositioningLookups.Extension);
        ReadOnlyMemory<byte>? gpos = Sanitizer.Run(
            Gpos(8),
            "GPOS",
            16_384,
            gposRoot,
            out int gposRepairs,
            CancellationToken.None
        );
        context.Require(gpos is not null && gposRepairs == 0, "a sound GPOS was not kept whole");
        context.Require(
            LayoutTable.Create(new TableReader(gpos!.Value, "GPOS")).GetLookupType(48) == PositioningLookups.Single,
            "GPOS lookup 0 is not a single positioning"
        );
        ReadOnlyMemory<byte>? repaired = Sanitizer.Run(
            Gpos(0x7FFF),
            "GPOS",
            16_384,
            gposRoot,
            out gposRepairs,
            CancellationToken.None
        );
        context.Require(repaired is not null && gposRepairs == 1, "a coverage offset past the GPOS table was not set to Null");

        // A mark attached to the base before it moves back by the base's advance and takes its offset.
        FontFace face = FontFile.Load(FontSamples.TrueType).Faces[0];
        var font = ShapingFont.Create(face.DefaultInstance);
        var buffer = new ShapingBuffer(2, 2, 1_000, CancellationToken.None)
        {
            Metrics = new GlyphMetrics(font, CancellationToken.None),
            Len = 2,
            Direction = ShapingDirection.LeftToRight,
            ScratchFlags = ScratchFlags.HasGposAttachment,
        };
        buffer.Pos[0] = new GlyphPosition { XAdvance = 500, XOffset = 20 };
        buffer.Pos[1] = new GlyphPosition
        {
            XOffset = 100,
            YOffset = 40,
            AttachChain = -1,
            AttachType = AttachType.Mark,
        };
        PositioningLookups.PositionFinishOffsets(font, buffer);
        context.Require(
            buffer.Pos[1].XOffset == -380 && buffer.Pos[1].YOffset == 40 && buffer.Pos[1].AttachChain == 0,
            $"the attached mark's offset is {buffer.Pos[1].XOffset}, {buffer.Pos[1].YOffset}"
        );
    }

    // A GPOS header: script 'latn' whose default language system lists feature 0, 'kern', of lookup 0, a single
    // positioning (format 1, x advance -50) of glyph 3 whose coverage is at the given offset from the subtable.
    private static byte[] Gpos(int coverageOffset)
    {
        ushort[] words =
        [
            1,
            0,
            10,
            30,
            44, // header
            1,
            0x6C61,
            0x746E,
            8, // script list
            4,
            0, // script
            0,
            0xFFFF,
            1,
            0, // language system
            1,
            0x6B65,
            0x726E,
            8, // feature list
            0,
            1,
            0, // feature
            1,
            4, // lookup list
            PositioningLookups.Single,
            0,
            1,
            8, // lookup
            1,
            (ushort)coverageOffset,
            4,
            unchecked((ushort)-50), // single positioning
            1,
            1,
            3, // coverage
        ];
        byte[] bytes = new byte[2 * words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            bytes[2 * i] = (byte)(words[i] >> 8);
            bytes[(2 * i) + 1] = (byte)words[i];
        }

        return bytes;
    }
}
