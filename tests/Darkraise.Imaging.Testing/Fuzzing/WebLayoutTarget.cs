using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>web-layout</c> target: the input, read as UTF-8, is parsed as a page under <see cref="MaxNodes"/>, styled for
/// an 800x600 viewport with its own style sheets, laid out with a measurer of fixed advances, painted, hit at the
/// viewport's centre, scrolled to the end and painted again. Images are 40x30.
/// </summary>
/// <remarks>
/// Styling, layout and painting refuse nothing, so any exception is a crash. Layout's own caps bound the work: the box
/// tree's depth, the box layouts one pass makes, a grid's tracks and a table's columns and spans.
/// </remarks>
public static class WebLayoutTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the parser.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>
    /// The node cap the page is parsed under. The heap ceiling counts every byte a run allocates, and styling, layout and
    /// painting allocate 33 to 60 KB a node on dense pages (measured in Debug at 20,000 nodes: 0.67 GB for cells or grid
    /// items, 1.24 GB for collapsed cells with overlapping spans).
    /// </summary>
    public const int MaxNodes = 3_000;

    private const float Width = 800;
    private const float Height = 600;

    // Not a field: FuzzTargets.All would initialize it before SharpFuzz maps its trace memory.
    private static HtmlParserOptions Options => new() { MaxNodes = MaxNodes };

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "web-layout",
            ["Darkraise.Layout", "Darkraise.Css"],
            [
                "src/Darkraise/Layout",
                "src/Darkraise/Css",
                "tests/Darkraise.Imaging.Testing/Fuzzing/WebLayoutTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "web-layout.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        string markup = Encoding.UTF8.GetString(input.Span);
        context.MarkIdentifyDone();

        HtmlDocument document = HtmlParser.Parse(markup, Options, context.CancellationToken);
        using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = Width, ViewportHeight = Height });
        DocumentLayout layout = DocumentLayout.Run(
            document,
            styles,
            FixedMeasurer.Instance,
            SimpleLineBreaker.Instance,
            Width,
            Height,
            _ => new ImageSize(40, 30)
        );
        _ = layout.Paint().HitTest(Width / 2, Height / 2);
        layout.ScrollTo(null, 0, float.MaxValue);
        _ = layout.Paint().Items.Count;
    }

    // Every font is the size asked for, with advances of half an em: layout depends on the measurer only through the
    // numbers it gives.
    private sealed class FixedMeasurer : ITextMeasurer
    {
        internal static readonly FixedMeasurer Instance = new();

        public FontHandle ResolveFont(FontQuery query) =>
            new(BitConverter.SingleToInt32Bits(float.IsFinite(query.Size) ? Math.Clamp(query.Size, 0, 10_000) : 16));

        public FontLineMetrics GetMetrics(FontHandle font)
        {
            float size = BitConverter.Int32BitsToSingle(font.Value);
            return new FontLineMetrics
            {
                Ascent = size * 0.8f,
                Descent = size * 0.2f,
                XHeight = size * 0.5f,
                ZeroAdvance = size * 0.5f,
                UnderlineOffset = size * 0.1f,
                UnderlineThickness = size * 0.05f,
                StrikeoutOffset = size * 0.3f,
                StrikeoutThickness = size * 0.05f,
            };
        }

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            if (caretOffsets.Length < text.Length + 1)
                throw new ArgumentException("Too few caret offsets.", nameof(caretOffsets));
            float advance = BitConverter.Int32BitsToSingle(font.Value) / 2;
            for (int i = 0; i <= text.Length; i++)
                caretOffsets[i] = i * advance;
            metrics = GetMetrics(font);
        }
    }
}
