using System.Globalization;
using System.Text;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Subsetting;

namespace Darkraise.AotTests.Modules;

internal static class FontChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Text/Fonts", "a TrueType font loads and describes itself", Describe));
        checks.Add(new("Text/Fonts/Sfnt", "a CFF font gives its metrics, vertical ones included, and its characters", Measure));
        checks.Add(new("Text/Fonts/TrueType", "a composite glyph gives its outline", Draw));
        checks.Add(new("Text/Fonts/TrueType/Hinting", "a letter is fitted to whole rows by the font's programs", Hint));
        checks.Add(new("Text/Fonts/Type1", "an encrypted font gives its names, characters and an accented letter", DrawType1));
        checks.Add(new("Text/Fonts/Variations", "a variable font gives an outline away from its default", DrawVaried));
        checks.Add(new("Text/Fonts/Cff", "a CID-keyed font gives an outline, in its table and alone", DrawCff));
        checks.Add(new("Text/Fonts/Cff", "a CFF2 font gives an outline away from its default", DrawCff2));
        checks.Add(new("Text/Fonts/Subsetting", "a TrueType glyph and a CFF glyph keep their outlines in a subset", Subset));
        checks.Add(new("Text/Fonts/Woff", "a WOFF and a WOFF2 font unpack to the font they were made from", Unpack));
    }

    private static void Describe(CheckContext context)
    {
        FontFace face = FontFile.Read(FontSamples.TrueType).Faces[0];
        using IByteSource source = ByteSource.FromMemory(FontSamples.TrueType);
        FontInfo info = FontFile.ReadInfoAsync(source).GetAwaiter().GetResult()[0];

        context.Require(face.Format == FontFormat.TrueType, $"the format is {face.Format}");
        context.Require(face.GlyphCount == 7, $"the font has {face.GlyphCount} glyphs");
        context.Require(face.Names.FullName == "Noto Sans Regular", $"the full name is {face.Names.FullName}");
        context.Require(info.Names.PostScriptName == "NotoSans-Regular", $"the name is {info.Names.PostScriptName}");
        context.Require(info.Style == face.Style, $"the description's style is {info.Style}, the face's {face.Style}");
        context.Require(face.GetGlyphName(6) == "eacute", $"glyph 6 is named {face.GetGlyphName(6)}");
        context.Require(face.Warnings.Count == 0, $"the font loaded with {face.Warnings.Count} warnings");
    }

    private static void Draw(CheckContext context)
    {
        var path = new SvgPath();
        FontBounds? box = FontFile.Read(FontSamples.TrueType).Faces[0].DefaultInstance.GetOutline(6, path);

        context.Require(box == new FontBounds(55, -10, 513, 766), $"the box is {box}");
        string text = path.ToString();
        context.Require(text.StartsWith("M292 546Q361 546 410.5 516", StringComparison.Ordinal), $"the outline is {text}");
        (int Contours, int Curves) counts = (text.Count(c => c == 'Z'), text.Count(c => c == 'Q'));
        context.Require(counts == (3, 25), $"the outline has {counts.Contours} contours and {counts.Curves} curves");
    }

    private static void Hint(CheckContext context)
    {
        HintedFont? font = FontFile.Read(FontSamples.TrueType).Faces[0].DefaultInstance.Hint(13);
        FontBounds? box = font?.GetOutline(1, new SvgPath());

        context.Require(font is not null, "the font is not hinted");
        context.Require(box is { YMin: 0, YMax: 9 }, $"the box is {box}");
    }

    private static void Subset(CheckContext context)
    {
        FontInstance font = FontFile.Read(FontSamples.TrueType).Faces[0].DefaultInstance,
            type1 = FontFile.Read(FontSamples.Type1).Faces[0].DefaultInstance;
        FontSubset letter = FontSubsetter.Create(font, [6]),
            accented = FontSubsetter.Create(type1, [3]);
        context.Require(letter.Glyphs.Count == 4, $"the letter and its parts are {letter.Glyphs.Count} glyphs");
        Same(font, 6, FontFile.Read(letter.Data));
        Same(type1, 3, FontFile.Read(accented.Data, new FontReadOptions { Format = FontFormat.Cff }));

        void Same(FontInstance whole, ushort glyph, FontFile part)
        {
            SvgPath expected = new(),
                actual = new();
            whole.GetOutline(glyph, expected);
            part.Faces[0].DefaultInstance.GetOutline(1, actual);
            context.Require(actual.ToString() == expected.ToString(), $"glyph {glyph} is {actual}, not {expected}");
        }
    }

    private static void DrawCff(CheckContext context)
    {
        FontFace face = FontFile.Read(FontSamples.VerticalCff).Faces[0];
        bool held = face.TryGetTable("CFF ", out ReadOnlyMemory<byte> table);
        context.Require(held, "the font has no CFF table");
        FontFace alone = FontFile.Read(table, new FontReadOptions { Format = FontFormat.Cff }).Faces[0];

        foreach (FontInstance instance in (FontInstance[])[face.DefaultInstance, alone.DefaultInstance])
        {
            var path = new SvgPath();
            FontBounds? box = instance.GetOutline(1, path);

            context.Require(box == new FontBounds(4, 0, 604, 733), $"the box is {box}");
            string text = path.ToString();
            context.Require(
                text.EndsWith(
                    "M191 297L227 410C253 493 277 572 300 658L304 658C328 573 351 493 378 410L413 297Z",
                    StringComparison.Ordinal
                ),
                $"the outline is {text}"
            );
            context.Require(instance.GetAdvanceWidth(1) == 608, $"glyph 1 is {instance.GetAdvanceWidth(1)} wide");
        }

        context.Require(alone.Names.Family == "Darkraise Test JP", $"the family is {alone.Names.Family}");
        context.Require(alone.UnitsPerEm == 1000, $"the font has {alone.UnitsPerEm} units per em");
    }

    private static void DrawCff2(CheckContext context)
    {
        FontFace face = FontFile.Read(FontSamples.Cff2).Faces[0];
        var path = new SvgPath();
        FontBounds? box = face.CreateInstance(new FontVariation("wght", 775)).GetOutline(2, path);

        context.Require(face.Format == FontFormat.Cff2, $"the format is {face.Format}");
        // Three quarters of the way to the heaviest, where the first region applies by 0.75 and the second by 0.5.
        string text = path.ToString();
        context.Require(text == "M100 0L520 0L520 700L120 700Z", $"the outline is {text}");
        context.Require(box == new FontBounds(100, 0, 520, 700), $"the box is {box}");
    }

    private static void Unpack(CheckContext context)
    {
        FontFace packed = FontFile.Read(FontSamples.Woff).Faces[0];
        FontFace plain = FontFile.Read(FontSamples.TrueType).Faces[0];
        using IByteSource source = ByteSource.FromMemory(FontSamples.Woff);
        FontInfo info = FontFile.ReadInfoAsync(source).GetAwaiter().GetResult()[0];

        context.Require(info.Names.FullName == plain.Names.FullName, $"the full name is {info.Names.FullName}");
        foreach (string tag in (string[])["cmap", "glyf", "head", "hmtx", "loca", "name", "post"])
        {
            bool held = packed.TryGetTable(tag, out ReadOnlyMemory<byte> table);
            held &= plain.TryGetTable(tag, out ReadOnlyMemory<byte> expected);
            context.Require(held && table.Span.SequenceEqual(expected.Span), $"the {tag} table differs");
        }

        // Of a WOFF2 font the outlines and advances are rebuilt.
        FontInstance rebuilt = FontFile.Read(FontSamples.Woff2).Faces[0].DefaultInstance;
        for (ushort glyph = 0; glyph < plain.GlyphCount; glyph++)
        {
            (var path, var expected) = (new SvgPath(), new SvgPath());
            bool agrees = rebuilt.GetOutline(glyph, path) == plain.DefaultInstance.GetOutline(glyph, expected);
            agrees &= rebuilt.GetAdvanceWidth(glyph) == plain.DefaultInstance.GetAdvanceWidth(glyph);
            context.Require(agrees && path.ToString() == expected.ToString(), $"glyph {glyph} is {path}, not {expected}");
        }
    }

    private static void DrawType1(CheckContext context)
    {
        FontFace face = FontFile.Read(FontSamples.Type1).Faces[0];
        var path = new SvgPath();
        ushort glyph = 0;
        bool mapped = face.CharacterMap is { } map && map.TryGetGlyph(0xC1, out glyph);
        context.Require(mapped && face.GetGlyphName(glyph) == "Aacute", $"U+00C1 is glyph {glyph}");
        FontBounds? box = face.DefaultInstance.GetOutline(glyph, path);

        context.Require(face.Format == FontFormat.Type1, $"the format is {face.Format}");
        context.Require(face.Names.PostScriptName == "Hand-Bold", $"the name is {face.Names.PostScriptName}");
        context.Require(face.Style.WeightClass == 700, $"the weight is {face.Style.WeightClass}");
        context.Require(
            face.DefaultInstance.GetAdvanceWidth(2) == 600.5f,
            $"A is {face.DefaultInstance.GetAdvanceWidth(2)} wide"
        );
        context.Require(box == new FontBounds(20, 0, 320, 730), $"the box is {box}");
        string text = path.ToString();
        context.Require(text == "M20 0L20 100L320 100ZM150 680C200 680 210 700 210 730Z", $"the outline is {text}");
    }

    private static void DrawVaried(CheckContext context)
    {
        FontFace face = FontFile.Read(FontSamples.Variable).Faces[0];
        FontInstance extreme = face.CreateInstance(new FontVariation("wght", 900), new FontVariation("wdth", 200));
        FontInstance named = face.CreateInstance([.. face.NamedInstances[0].Variations]);
        var path = new SvgPath();
        extreme.GetOutline(1, path);
        FontBounds? box = named.GetOutline(1, new SvgPath());

        context.Require(
            face.Axes is [{ Tag: "wght", Maximum: 900 }, { Tag: "wdth" }],
            $"the axes are {string.Join(", ", face.Axes)}"
        );
        context.Require(face.Warnings is [{ Table: "avar" }], $"the warnings are {string.Join(", ", face.Warnings)}");
        string text = path.ToString();
        context.Require(text == "M110 0L110 700L530 700L530 0Z", $"the outline is {text}");
        context.Require(extreme.GetAdvanceWidth(1) == 660, $"A is {extreme.GetAdvanceWidth(1)} wide");
        // The named instance is at 0.6 of the weight axis, which avar bends to 0.4.
        context.Require(box is { } b && Math.Abs(b.XMin - 104) < 0.01f && Math.Abs(b.XMax - 496) < 0.01f, $"the box is {box}");
    }

    private static void Measure(CheckContext context)
    {
        FontInstance instance = FontFile.Read(FontSamples.VerticalCff).Faces[0].DefaultInstance;

        context.Require(instance.Metrics.Ascender == 1160, $"the ascender is {instance.Metrics.Ascender}");
        context.Require(instance.GetAdvanceWidth(1) == 608, $"glyph 1 is {instance.GetAdvanceWidth(1)} wide");
        context.Require(instance.GetAdvanceHeight(1) == 1000, $"glyph 1 is {instance.GetAdvanceHeight(1)} high");
        context.Require(instance.GetTopSideBearing(1) == 147, $"glyph 1's bearing is {instance.GetTopSideBearing(1)}");
        ushort glyph = 0;
        bool mapped = instance.Face.CharacterMap is { } map && map.TryGetGlyph(0x3042, out glyph);
        context.Require(mapped && glyph == 3, $"U+3042 is glyph {glyph}");
        context.Require(instance.GetVerticalOrigin(1) == 880, $"glyph 1's origin is {instance.GetVerticalOrigin(1)}");
    }

    private sealed class SvgPath : IGlyphOutlineSink
    {
        private readonly StringBuilder _path = new();

        public void MoveTo(float x, float y) => Add($"M{x} {y}");

        public void LineTo(float x, float y) => Add($"L{x} {y}");

        public void QuadraticTo(float controlX, float controlY, float x, float y) => Add($"Q{controlX} {controlY} {x} {y}");

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            Add($"C{control1X} {control1Y} {control2X} {control2Y} {x} {y}");

        public void Close() => _path.Append('Z');

        public override string ToString() => _path.ToString();

        private void Add(FormattableString step) => _path.Append(step.ToString(CultureInfo.InvariantCulture));
    }
}
