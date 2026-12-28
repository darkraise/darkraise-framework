using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Ocr;
using Darkraise.Tests.Ocr;
using static Darkraise.Tests.Ocr.TinyModel;

namespace Darkraise.Imaging.Testing.Fuzzing;

using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

/// <summary>
/// The <c>ocr-read</c> target: an <c>M</c> and a recognition model, with which a small page is read, or a <c>P</c>, a byte of
/// options, a width and a grey picture, which a small model reads. What is read lies in the picture, and is the same again.
/// </summary>
public static class OcrReadTarget
{
    /// <summary>A larger input returns before the reader.</summary>
    public const int MaxBytes = 65_536;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "ocr-read",
            ["Darkraise.Ocr"],
            [
                "src/Darkraise/Ocr",
                "tests/Darkraise.Core.Tests/Ocr/TinyModel.cs",
                "tests/Darkraise.Core.Tests/Ocr/TinyPage.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/OcrReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 26, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "ocr-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    /// <summary>The seeds, by their names.</summary>
    internal static Dictionary<string, byte[]> Seeds()
    {
        const int Letters = 5;
        byte[] first = Layers.Input(Height),
            columns = Layers.Block("Reconfig", 1, 1, Height);
        var seeds = new Dictionary<string, byte[]>
        {
            ["model-bytes"] = Model(new TinyModel()),
            ["model-floats"] = Model(new TinyModel { IsBytes = false }),
            // The layers of Tesseract's own models, smaller.
            ["model-layers"] = Model(
                new TinyModel
                {
                    Network = Layers.Series(
                        first,
                        Layers.Block("Convolve", 1, 1, 1),
                        Layers.FullyConnected("Tanh", Some(9, 4), true),
                        Layers.Block("Maxpool", 4, 3, 3),
                        Layers.Holder("TTBReversed", Layers.Holder("XYTranspose", Layers.Lstm(4, 6, true, true))),
                        Layers.Lstm(6, 6, true),
                        Layers.Holder("RTLReversed", Layers.Lstm(6, 6, true)),
                        Layers.FullyConnected("Softmax", Some(6, Letters), true)
                    ),
                }
            ),
            ["model-parallel"] = Model(
                new TinyModel
                {
                    Network = Layers.Series(
                        first,
                        columns,
                        Layers.Holder(
                            "Parallel",
                            Layers.Lstm(Height, 3, false),
                            Layers.FullyConnected("Relu", Some(Height, 3), false)
                        ),
                        Layers.FullyConnected("Logistic", Some(6, 4), false),
                        Layers.FullyConnected("Softmax", Some(4, Letters), false)
                    ),
                }
            ),
        };
        // The punctuation is a word alone, or one with an A behind it.
        var words = new TinyModel();
        words.Parts[18] = words.Words([0], [0, 1]);
        words.Parts[19] = words.Words([3, 1, 2], [3, 1, 1, 2], [2, 3]);
        words.Parts[20] = words.Words([1, 1]);
        seeds["model-words"] = Model(words);
        // Longer codes than one label, as Chinese characters have.
        seeds["model-codes"] = Model(
            new TinyModel
            {
                Codes =
                [
                    [0],
                    [1, 2],
                    [1, 3],
                    [3],
                    [NullLabel],
                ],
            }
        );

        seeds["page-lines"] = Picture(1, new TinyPage(240, 120).Write(10, 20, "CABBAC BAC").Write(10, 70, "ABBA CAB"));
        seeds["page-turned"] = Picture(1, new TinyPage(240, 120).Write(10, 20, "CABBACABAC").Write(10, 70, "ABBACCAB").Turn(1));
        seeds["page-dark"] = Picture(0, new TinyPage(200, 100, 20).Write(10, 30, "CABBAC BAC", 230));
        seeds["line"] = Picture(2, new TinyPage(200, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "ABC CA"));
        var table = new TinyPage(230, 230);
        for (int row = 0; row < 4; row++)
            table.Write(4, 10 + 50 * row, "CA").Write(90, 10 + 50 * row, "B").Write(170, 10 + 50 * row, "AC");
        seeds["page-table"] = Picture(1, table);
        var halves = new TinyPage(250, 250);
        for (int row = 0; row < 8; row++)
            halves.Write(4, 4 + 30 * row, "CABBA").Write(144, 4 + 30 * row, "ACCAB");
        seeds["page-columns"] = Picture(1, halves);
        return seeds;
    }

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is < 4 or > MaxBytes)
            return;
        if (input.Span[0] == 'M')
        {
            TextRecognizer model = TextRecognizer.Create(input[1..]);
            context.MarkIdentifyDone();
            using PixelBuffer line = new TinyPage(200, TinyPage.LineHeight).Write(4, TinyPage.LineTop, "ABC CA").ToPicture();
            Read(model, line, TextLayout.Line, true, context.CancellationToken);
            return;
        }

        (int choice, int width) = (input.Span[1], input.Span[2] + 1);
        ReadOnlySpan<byte> pixels = input.Span[3..];
        int height = pixels.Length / width;
        if (input.Span[0] != 'P' || height == 0)
            return;
        context.MarkIdentifyDone();
        using PixelBuffer picture = PixelBuffer.Allocate(width, height, PixelFormat.Gray8);
        for (int y = 0; y < height; y++)
            pixels.Slice(y * width, width).CopyTo(picture.GetRow(0, y));
        TextRecognizer small = TextRecognizer.Create(new TinyModel().ToArray());
        Read(small, picture, (TextLayout)(choice % 3), (choice & 128) == 0, context.CancellationToken);
    }

    private static void Read(
        TextRecognizer recognizer,
        PixelBuffer picture,
        TextLayout layout,
        bool findsRotation,
        CancellationToken token
    )
    {
        RecognizedPage page = recognizer.Read(picture, Options(1), token);
        foreach (RecognizedLine line in page.Blocks.SelectMany(block => block.Lines))
        {
            if (line.Words.Count == 0)
                throw new InvalidOperationException("A line has no words.");
            foreach (RecognizedWord word in line.Words)
            {
                if (word.Text.Length == 0 || word.Confidence is not (>= 0 and <= 1))
                    throw new InvalidOperationException("A word has no text or no certainty.");
                Check(word.Bounds, picture);
            }

            Check(line.Bounds, picture);
        }

        if (recognizer.Read(picture, Options(2), token).Text != page.Text)
            throw new InvalidOperationException("The page has another text when it is read again.");

        TextRecognizerOptions Options(int threads) =>
            new()
            {
                Layout = layout,
                FindRotation = findsRotation,
                MinimumConfidence = 0,
                MaxDegreeOfParallelism = threads,
            };
    }

    private static void Check(RectD bounds, PixelBuffer picture)
    {
        // A page that was turned a little has rounded places.
        const double Slack = 2;
        if (
            !(bounds.X >= -Slack && bounds.Y >= -Slack && bounds.Width >= 0 && bounds.Height >= 0)
            || !(bounds.X + bounds.Width <= picture.Width + Slack && bounds.Y + bounds.Height <= picture.Height + Slack)
        )
            throw new InvalidOperationException($"{bounds} is not in the picture.");
    }

    private static byte[] Model(TinyModel model) => [(byte)'M', .. model.ToArray()];

    private static byte[] Picture(byte choice, TinyPage page)
    {
        using PixelBuffer picture = page.ToPicture();
        var bytes = new List<byte> { (byte)'P', choice, (byte)(picture.Width - 1) };
        for (int y = 0; y < picture.Height; y++)
            bytes.AddRange(picture.GetRow(0, y)[..picture.Width]);
        return [.. bytes];
    }

    // Weights that are neither all the same nor by chance.
    private static double[][] Some(int inputs, int outputs) =>
        [
            .. Enumerable
                .Range(0, outputs)
                .Select(y => Enumerable.Range(0, inputs + 1).Select(x => (x * 7 + y * 5) % 13 / 6.5 - 0.9).ToArray()),
        ];
}
