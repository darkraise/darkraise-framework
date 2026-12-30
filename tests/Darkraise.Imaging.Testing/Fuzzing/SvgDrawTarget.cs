using Darkraise.Graphics;
using Darkraise.Graphics.Svg;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Text.FontCollections;

namespace Darkraise.Imaging.Testing.Fuzzing;

using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

/// <summary>
/// The <c>svg-draw</c> target: the whole input is an SVG document, drawn on a small picture with one small font. The
/// document's reader has a target of its own, <c>svg-read</c>, and so do the canvas, the fonts and the picture formats.
/// </summary>
public static class SvgDrawTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int Size = 40;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "svg-draw",
            ["Darkraise.Graphics.Svg"],
            [
                "src/Darkraise/Graphics/Svg",
                "src/Darkraise/Imaging/Svg",
                "tests/Darkraise.Imaging.Testing/Fuzzing/SvgDrawTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/svg-draw.ttf",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 22, IdentifyBudget: 1 << 20, BufferBudget: 1 << 26, HeapCeiling: 1 << 28),
            "svg-draw.dict",
            false,
            Run,
            FontRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        SvgDocumentInfo info = SvgDocument.Read(input, context.CancellationToken);
        context.MarkIdentifyDone();
        var request = new SvgRasterRequest(new RectD(0, 0, info.Width, info.Height), Size, Size);
        using PixelBuffer drawn = Drawing.Rasterizer.Rasterize(input, info, request, context.CancellationToken);
        CheckColours(drawn);
    }

    // The picture is premultiplied, so no colour is above its alpha.
    private static void CheckColours(PixelBuffer drawn)
    {
        for (int y = 0; y < Size; y++)
        {
            ReadOnlySpan<byte> row = drawn.GetRow(0, y)[..(Size * 4)];
            for (int x = 0; x < row.Length; x += 4)
            {
                if (Math.Max(row[x], Math.Max(row[x + 1], row[x + 2])) > row[x + 3])
                    throw new InvalidOperationException($"The pixel {x / 4}, {y} has a colour above its alpha.");
            }
        }
    }

    // Nested, so that only a run initializes it: FuzzTargets.All does not, before SharpFuzz maps its trace memory.
    private static class Drawing
    {
        internal static readonly SvgRasterizer Rasterizer = new(
            new SvgOptions
            {
                Fonts = new FontCollectionBuilder().Add(ReadFont()).Build(),
                Limits = new SvgLimits
                {
                    MaxElements = 2_000,
                    MaxWork = 30_000_000,
                    MaxImagePixels = 1 << 16,
                    MaxFilterPixels = 1 << 16,
                    Graphics = new GraphicsLimits
                    {
                        MaxPathPoints = 16_384,
                        MaxEdgePixels = 1 << 20,
                        MaxLayerBytes = 1 << 22,
                    },
                },
            }
        );

        private static byte[] ReadFont()
        {
            using Stream stream = typeof(SvgDrawTarget).Assembly.GetManifestResourceStream("svg-draw.ttf")!;
            byte[] font = new byte[stream.Length];
            stream.ReadExactly(font);
            return font;
        }
    }
}
