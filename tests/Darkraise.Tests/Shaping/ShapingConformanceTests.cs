using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Imaging;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// HarfBuzz 11.4.5's shaping tests, as conformance/shaping and shaping-nightly keep them, give their glyphs, clusters,
/// positions and flags (text shaping plan D14). Each group has its theory; its rows are slices of the group's running
/// cases in each set, so a row names the cases that fail in it.
/// </summary>
[Trait("Category", "Conformance")]
public sealed partial class ShapingConformanceTests
{
    private const int CasesPerRow = 250;

    private const int MaxReported = 20;

    private static readonly ConcurrentDictionary<string, FontFile> Files = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, ShapingFont> Fonts = new(StringComparer.Ordinal);

    public static IEnumerable<TheoryDataRow<string, int>> BasicRows() => Rows("basic");

    [Theory]
    [MemberData(nameof(BasicRows))]
    public void Basic(string corpus, int row) => Run(corpus, "basic", row);

    public static IEnumerable<TheoryDataRow<string, int>> GsubRows() => Rows("gsub");

    [Theory]
    [MemberData(nameof(GsubRows))]
    public void Gsub(string corpus, int row) => Run(corpus, "gsub", row);

    public static IEnumerable<TheoryDataRow<string, int>> GposRows() => Rows("gpos");

    [Theory]
    [MemberData(nameof(GposRows))]
    public void Gpos(string corpus, int row) => Run(corpus, "gpos", row);

    public static IEnumerable<TheoryDataRow<string, int>> ExtendedRows() => Rows("extended");

    [Theory]
    [MemberData(nameof(ExtendedRows))]
    public void Extended(string corpus, int row) => Run(corpus, "extended", row);

    public static IEnumerable<TheoryDataRow<string, int>> ArabicRows() => Rows("arabic");

    [Theory]
    [MemberData(nameof(ArabicRows))]
    public void Arabic(string corpus, int row) => Run(corpus, "arabic", row);

    public static IEnumerable<TheoryDataRow<string, int>> IndicRows() => Rows("indic");

    [Theory]
    [MemberData(nameof(IndicRows))]
    public void Indic(string corpus, int row) => Run(corpus, "indic", row);

    public static IEnumerable<TheoryDataRow<string, int>> UseRows() => Rows("use");

    [Theory]
    [MemberData(nameof(UseRows))]
    public void Use(string corpus, int row) => Run(corpus, "use", row);

    private static IEnumerable<TheoryDataRow<string, int>> Rows(string group)
    {
        int index = Array.IndexOf(ShapingCorpus.Groups, group);
        foreach (string corpus in (string[])[ShapingCorpus.Commit, ShapingCorpus.Nightly])
        {
            int count = ShapingCorpusFloorTests.PinnedGroups[corpus][index];
            for (int row = 0; row * CasesPerRow < count; row++)
                yield return new TheoryDataRow<string, int>(corpus, row);
        }
    }

    private static void Run(string corpus, string group, int row)
    {
        ShapingCorpus.Require(corpus, "cases.json");
        ShapingCase[] cases =
        [
            .. ShapingCorpus
                .Sets.Single(set => set.Corpus == corpus)
                .Cases.Where(c => c.Group == group && ShapingCorpus.IsRunning(c))
                .Skip(row * CasesPerRow)
                .Take(CasesPerRow),
        ];
        Assert.NotEmpty(cases);

        var failures = new List<string>();
        foreach (ShapingCase c in cases)
        {
            ShapingCorpus.Require(corpus, c.Font!);
            string? failure;
            try
            {
                failure = Check(c);
            }
            catch (Exception exception) when (exception is not Xunit.Sdk.SkipException)
            {
                failure = $"{exception.GetType().Name}: {exception.Message}";
            }

            if (failure is not null)
                failures.Add($"{c.Id} ({c.Options}): {failure}");
        }

        Assert.True(
            failures.Count == 0,
            $"{failures.Count} of {cases.Length} cases fail:\n" + string.Join("\n", failures.Take(MaxReported))
        );
    }

    // The difference from HarfBuzz's expectation, or null; the font comes from `fonts`, by default the theory's own.
    internal static string? Check(ShapingCase c, ConcurrentDictionary<string, ShapingFont>? fonts = null)
    {
        HbOptions options = HbOptions.Parse(c.Options);
        ShapingFont font = FontFor(c, options, fonts ?? Fonts);

        var text = new StringBuilder();
        foreach (int cp in c.Before)
            text.Append(char.ConvertFromUtf32(cp));
        int start = text.Length;
        var unitToIndex = new Dictionary<int, int>();
        var indexToUnit = new List<int>();
        for (int i = 0; i < c.Text.Count; i++)
        {
            unitToIndex[text.Length - start] = i;
            indexToUnit.Add(text.Length);
            text.Append(char.ConvertFromUtf32(c.Text[i]));
        }
        int length = text.Length - start;
        indexToUnit.Add(text.Length);
        foreach (int cp in c.After)
            text.Append(char.ConvertFromUtf32(cp));

        ShapingOptions shaping = ShapingOptionsFor(options, indexToUnit);
        if (c.Expected == "*")
        {
            // HarfBuzz reaches a buffer cap on such a font and marks the buffer unsuccessful; this port throws (D11).
            try
            {
                TextShaper.Shape(font, text.ToString(), start, length, shaping);
            }
            catch (ImageLimitExceededException) { }
            return null;
        }

        GlyphRun run = TextShaper.Shape(font, text.ToString(), start, length, shaping);

        Show show = Show.From(options);
        string[] expected = Entries(c.Glyphs ?? c.Expected);
        ShapedGlyph[] actual = run.Glyphs.ToArray();
        string ours = Serialize(c, font, actual, show, unitToIndex, start, options);
        if (expected.Length != actual.Length)
            return $"{actual.Length} glyphs, expected {expected.Length}: got {ours}, expected {c.Glyphs ?? c.Expected}";

        bool exactPositions = options.Value("--font-size") is null && options.Value("--variations") is null;
        float scale = Scale(options, font);
        float penX = 0,
            penY = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            Match m = EntryPattern().Match(expected[i]);
            if (!m.Success)
                return $"unreadable expectation {expected[i]}";
            ShapedGlyph g = actual[i];
            string glyph =
                c.Glyphs is not null || !show.Names ? g.GlyphId.ToString(CultureInfo.InvariantCulture) : Name(font, g.GlyphId);
            bool same =
                m.Groups["g"].Value == glyph
                && (
                    !show.Clusters || m.Groups["c"].Value == unitToIndex[g.Cluster - start].ToString(CultureInfo.InvariantCulture)
                )
                && (!show.Flags || Flags(m) == (int)g.Flags);
            if (show.Positions)
            {
                same &=
                    Near(penX + g.XOffset, Number(m, "x"), scale, exactPositions)
                    && Near(penY + g.YOffset, Number(m, "y"), scale, exactPositions)
                    && (!show.Advances || Near(g.XAdvance, Number(m, "a"), scale, exactPositions))
                    && (!show.Advances || Near(g.YAdvance, Number(m, "b"), scale, exactPositions));
            }

            if (!same)
                return $"glyph {i} differs: got {ours}, expected {c.Glyphs ?? c.Expected}";
            if (!show.Advances)
            {
                // hb_buffer_serialize prints the pen position plus the offset when it leaves the advances out.
                penX += g.XAdvance;
                penY += g.YAdvance;
            }
        }

        return null;
    }

    private static ShapingOptions ShapingOptionsFor(HbOptions options, List<int> indexToUnit)
    {
        var features = new List<FontFeature>();
        if (options.Value("--features") is { } list)
        {
            foreach (string item in list.Split(','))
            {
                if (item.Trim().Length == 0)
                    continue;
                FontFeature feature = FontFeature.Parse(item);
                if (!feature.IsGlobal)
                {
                    // hb-shape counts code points of the item; this API counts UTF-16 units of the whole text.
                    int Unit(int index) => index >= indexToUnit.Count - 1 ? FontFeature.GlobalEnd : indexToUnit[index];
                    feature = new FontFeature(feature.Tag, feature.Value, Unit(feature.Start), Unit(feature.End));
                }
                features.Add(feature);
            }
        }

        ShapingFlags flags = ShapingFlags.None;
        if (options.Has("--bot"))
            flags |= ShapingFlags.BeginningOfText;
        if (options.Has("--eot"))
            flags |= ShapingFlags.EndOfText;
        if (options.Has("--preserve-default-ignorables"))
            flags |= ShapingFlags.PreserveDefaultIgnorables;
        if (options.Has("--remove-default-ignorables"))
            flags |= ShapingFlags.RemoveDefaultIgnorables;
        if (options.Has("--unsafe-to-concat"))
            flags |= ShapingFlags.ProduceUnsafeToConcat;
        if (options.Has("--safe-to-insert-tatweel"))
            flags |= ShapingFlags.ProduceSafeToInsertTatweel;

        return new ShapingOptions
        {
            Direction = options.Value("--direction") is { Length: > 0 } d
                ? char.ToLowerInvariant(d[0]) switch
                {
                    'l' => ShapingDirection.LeftToRight,
                    'r' => ShapingDirection.RightToLeft,
                    't' => ShapingDirection.TopToBottom,
                    'b' => ShapingDirection.BottomToTop,
                    _ => null,
                }
                : null,
            Script = options.Value("--script") is { Length: 4 } s ? (UnicodeScript)ScriptTag(s) : UnicodeScript.None,
            Language = options.Value("--language"),
            Features = features,
            ClusterLevel = options.Value("--cluster-level") is { } level
                ? (ShapingClusterLevel)int.Parse(level, CultureInfo.InvariantCulture)
                : ShapingClusterLevel.MonotoneGraphemes,
            Flags = flags,
        };
    }

    // hb_script_from_string: an ISO 15924 code, its first letter upper-cased and the rest lower-cased.
    private static uint ScriptTag(string code)
    {
        uint tag = 0;
        for (int i = 0; i < 4; i++)
            tag = (tag << 8) | (byte)(i == 0 ? char.ToUpperInvariant(code[i]) : char.ToLowerInvariant(code[i]));
        return tag;
    }

    // Creates the case's font in `fonts` unless it is there, without shaping with it.
    internal static void AddFont(ShapingCase c, ConcurrentDictionary<string, ShapingFont> fonts) =>
        FontFor(c, HbOptions.Parse(c.Options), fonts);

    private static ShapingFont FontFor(ShapingCase c, HbOptions options, ConcurrentDictionary<string, ShapingFont> fonts)
    {
        string path = ShapingCorpus.Path(c.Corpus, c.Font!);
        string variations = options.Value("--variations") ?? "";
        return fonts.GetOrAdd(
            $"{path}#{c.FaceIndex}#{variations}",
            _ =>
            {
                FontFile file = Files.GetOrAdd(path, p => FontFile.Load(File.ReadAllBytes(p)));
                FontFace face = file.Faces[c.FaceIndex];
                FontVariation[] settings =
                [
                    .. variations
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(v => v.Split('='))
                        .Select(v => new FontVariation(v[0].PadRight(4), float.Parse(v[1], CultureInfo.InvariantCulture))),
                ];
                return ShapingFont.Create(face.CreateInstance(settings));
            }
        );
    }

    // hb-shape scales positions by the font size over the units per em; without a size they are font units.
    private static float Scale(HbOptions options, ShapingFont font) =>
        options.Value("--font-size") is { } size
            ? float.Parse(size.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)[0], CultureInfo.InvariantCulture)
                / font.Instance.Face.UnitsPerEm
            : 1;

    private static bool Near(float ours, int expected, float scale, bool exact) =>
        exact ? ours == expected : Math.Abs((ours * scale) - expected) <= 1;

    private static int Number(Match m, string name) =>
        m.Groups[name].Success ? int.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture) : 0;

    private static int Flags(Match m) =>
        m.Groups["f"].Success ? int.Parse(m.Groups["f"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;

    private static string Name(ShapingFont font, ushort glyph) => font.Instance.Face.GetGlyphName(glyph) ?? $"gid{glyph}";

    private static string[] Entries(string text) => text.Length <= 2 ? [] : text[1..^1].Split('|');

    // Our run in hb-shape's form, for the failure message.
    private static string Serialize(
        ShapingCase c,
        ShapingFont font,
        ShapedGlyph[] glyphs,
        Show show,
        Dictionary<int, int> unitToIndex,
        int start,
        HbOptions options
    )
    {
        float scale = Scale(options, font);
        float penX = 0,
            penY = 0;
        var parts = new List<string>();
        foreach (ShapedGlyph g in glyphs)
        {
            var part = new StringBuilder(
                c.Glyphs is not null || !show.Names ? g.GlyphId.ToString(CultureInfo.InvariantCulture) : Name(font, g.GlyphId)
            );
            if (show.Clusters)
                part.Append('=').Append(unitToIndex.TryGetValue(g.Cluster - start, out int index) ? index : -1);
            if (show.Positions)
            {
                float x = penX + g.XOffset,
                    y = penY + g.YOffset;
                if (x != 0 || y != 0)
                    part.Append(CultureInfo.InvariantCulture, $"@{x * scale},{y * scale}");
                if (show.Advances)
                {
                    part.Append(CultureInfo.InvariantCulture, $"+{g.XAdvance * scale}");
                    if (g.YAdvance != 0)
                        part.Append(CultureInfo.InvariantCulture, $",{g.YAdvance * scale}");
                }
            }
            if (!show.Advances)
            {
                penX += g.XAdvance;
                penY += g.YAdvance;
            }
            if (show.Flags && g.Flags != 0)
                part.Append('#').Append(((int)g.Flags).ToString("X", CultureInfo.InvariantCulture));
            parts.Add(part.ToString());
        }
        return "[" + string.Join("|", parts) + "]";
    }

    [GeneratedRegex(
        @"^(?<g>[^=@+#]+)(=(?<c>\d+))?(@(?<x>-?\d+),(?<y>-?\d+))?(\+(?<a>-?\d+)(,(?<b>-?\d+))?)?(#(?<f>[0-9A-Fa-f]+))?$"
    )]
    private static partial Regex EntryPattern();

    // What hb-shape printed for the case (shape-format.hh's options).
    private readonly record struct Show(bool Names, bool Clusters, bool Positions, bool Advances, bool Flags)
    {
        public static Show From(HbOptions options)
        {
            bool ned = options.Has("--ned");
            return new Show(
                !options.Has("--no-glyph-names"),
                !(ned || options.Has("--no-clusters")),
                !options.Has("--no-positions"),
                !(ned || options.Has("--no-advances")),
                options.Has("--show-flags")
            );
        }
    }
}
