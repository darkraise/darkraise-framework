using System.Buffers.Binary;
using System.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>text-shaping</c> target, after HarfBuzz's <c>hb-shape-fuzzer.cc</c>: the whole input is a font, loaded under the
/// font targets' limits, that shapes HarfBuzz's fixed string, a sample of each shaper by forced script and the input's last
/// 256 bytes as UTF-16, each with the default features, with every feature the font lists, and at one variation location;
/// the fixed string once vertically; then a block of all of them laid out through a fallback to a font built in code.
/// A step that refuses with one of the three documented types ends that step only.
/// </summary>
public static class TextShapingTarget
{
    public const string FixedText = "ABCDEXYZ123@_%&)*$!";

    public const int MaxTailBytes = 256;

    private const int MaxFeatures = 64;

    // One sample per shaper, the code points of a commit-gate or nightly corpus case (named after it).
    private static readonly (string Text, UnicodeScript Script)[] Samples =
    [
        ("AxEyDyy", UnicodeScript.Latin), // in-house/aat-morx/1
        ("\u0628\u0628\u06D2", UnicodeScript.Arabic), // in-house/nested-mark-filtering-sets/1
        ("\u0718\u070F\u0718\u0718.", UnicodeScript.Syriac), // in-house/arabic-stch/1
        ("\u05D4\u05B7\u05E9\u05BC\u05C1\u05B8\u05DE\u05B4\u05DD", UnicodeScript.Hebrew), // in-house/cluster/4
        ("\u0B95\u0BCD \u0B9A\u0BCD", UnicodeScript.Tamil), // in-house/aat-morx/2
        ("\u179A\u1784\u17D2\u179F\u200C\u17CA\u17B8 ", UnicodeScript.Khmer), // in-house/indic-joiners/1
        ("\u1004\u103A\u1039\u101B\u103D\u102D", UnicodeScript.Myanmar), // in-house/ligature-id/36
        ("\u1000\u103A\u1004\u1037\u1039\u1041", (UnicodeScript)0x51616167), // in-house/myanmar-zawgyi/1, Qaag
        ("\u1B15\u1B44\u1B16\u1B02", UnicodeScript.Balinese), // text-rendering-tests/SHBALI-1/3
        ("\u0E01\u0E31\u0E4D\u0E32", UnicodeScript.Thai), // in-house/sara-am/14
        ("\uAFC7\uAFC8\uAFC9\uB02B\uB02C\uB02D", UnicodeScript.Hangul), // aots/cmap4/5
    ];

    public static FuzzTarget Target { get; } =
        new(
            "text-shaping",
            TextRun.Prefixes,
            TextRun.Sources("TextShapingTarget.cs"),
            TextRun.FontBudgets,
            "text-shaping.dict",
            false,
            Run,
            TextRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > FontRun.MaxFileBytes)
        {
            return;
        }

        CancellationToken token = context.CancellationToken;
        FontFile file = FontFile.Load(input, new FontLoadOptions { Limits = FontRun.Limits }, token);
        context.MarkIdentifyDone();
        FontFace face = file.Faces[0];
        ShapingFont font = ShapingFont.Create(face.DefaultInstance, TextRun.Limits, token);
        ShapingFont? varied = null;
        if (face.Axes.Count > 0)
        {
            Step(() => varied = ShapingFont.Create(face.CreateInstance(FontRun.Settings(face)), TextRun.Limits, token));
        }

        FontFeature[] listed = Listed(face);
        string tail = TextRun.Utf16(input.Span[Math.Max(0, input.Length - MaxTailBytes)..]);
        (string Text, UnicodeScript Script)[] texts = [(FixedText, UnicodeScript.None), .. Samples, (tail, UnicodeScript.None)];
        for (int i = 0; i < texts.Length; i++)
        {
            var options = new ShapingOptions
            {
                Script = texts[i].Script,
                ClusterLevel = (ShapingClusterLevel)(i % 4),
                Flags = ShapingFlags.BeginningOfText | ShapingFlags.EndOfText,
            };
            Shape(font, texts[i].Text, options, token);
            Shape(font, texts[i].Text, options with { Features = listed }, token);
            if (varied is not null)
            {
                Shape(varied, texts[i].Text, options, token);
            }
        }

        Shape(font, FixedText, new ShapingOptions { Direction = ShapingDirection.TopToBottom }, token);

        var fonts = new FontFallback([font, TextRun.Load(TextRun.EveryCharacterFont, token)]);
        string block = string.Join('\n', texts.Select(text => text.Text));
        foreach (TextRange cluster in Graphemes.Enumerate(block, token))
        {
            ReadOnlySpan<char> characters = block.AsSpan(cluster.Start, cluster.Length);
            int selected = fonts.SelectFont(characters);
            TextRun.Promise(
                selected is 0 or 1 || (selected == -1 && TextRun.IsDefaultIgnorable(characters)),
                $"The fallback selects font {selected} of two."
            );
        }

        Step(() => TextRun.LayOut(block, fonts, LineOverflow.Overflow, token));
    }

    private static void Shape(ShapingFont font, string text, ShapingOptions options, CancellationToken cancellationToken) =>
        Step(() =>
            TextRun.CheckRun(TextShaper.Shape(font, text, 0, text.Length, options, cancellationToken), options.ClusterLevel)
        );

    // A refusal of one step leaves the others to run, as HarfBuzz shapes each string whatever the one before did.
    private static void Step(Action step)
    {
        try
        {
            step();
        }
        catch (Exception error) when (TextRun.IsExpected(error)) { }
    }

    // The feature tags of GSUB's and GPOS's feature lists that are tags, at most 64, in order and once each.
    private static FontFeature[] Listed(FontFace face)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string name in (string[])["GSUB", "GPOS"])
        {
            if (!face.TryGetTable(name, out ReadOnlyMemory<byte> table) || table.Length < 10)
            {
                continue;
            }

            ReadOnlySpan<byte> data = table.Span;
            int list = BinaryPrimitives.ReadUInt16BigEndian(data[6..]);
            if (list + 2 > data.Length)
            {
                continue;
            }

            int count = BinaryPrimitives.ReadUInt16BigEndian(data[list..]);
            for (int i = 0; i < count && tags.Count < MaxFeatures && list + 8 + (6 * i) <= data.Length; i++)
            {
                string tag = Encoding.Latin1.GetString(data.Slice(list + 2 + (6 * i), 4));
                if (FontFeature.IsTag(tag))
                {
                    tags.Add(tag);
                }
            }
        }

        return [.. tags.Select(tag => new FontFeature(tag))];
    }
}
