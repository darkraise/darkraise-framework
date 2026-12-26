using Darkraise.Pdf;

namespace Darkraise.Imaging.Testing.Fuzzing;

using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

/// <summary>
/// The <c>pdf-draw</c> target: the whole input is a PDF file whose first pages are drawn, small. A picture has the size of
/// its page and no clear pixel, since it lies on white.
/// </summary>
public static class PdfDrawTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int MaxDrawnPages = 2;

    // The longer side of a picture. A smaller page is not made larger than it is.
    private const double Side = 128;

    // Made when it is first used: the fuzzer's own memory is not there yet when the targets are listed.
    private static readonly Lazy<PdfLimits> Limits = new(() =>
        new PdfLimits
        {
            MaxStructureBytes = 1 << 23,
            MaxStreamBytes = 1 << 20,
            MaxContentBytes = 1 << 22,
            MaxDrawingWork = 1 << 24,
            MaxPages = 1_000,
        }
    );

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "pdf-draw",
            ["Darkraise.Pdf"],
            [
                "src/Darkraise/Pdf",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PdfDrawTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 22, IdentifyBudget: 1 << 25, BufferBudget: 1 << 27, HeapCeiling: 1 << 28),
            "pdf-draw.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using PdfDocument document = PdfDocument.Open(
            input,
            new PdfOpenOptions { Limits = Limits.Value },
            context.CancellationToken
        );
        int count = Math.Min(document.Pages.Count, MaxDrawnPages);
        context.MarkIdentifyDone();
        for (int i = 0; i < count; i++)
            Draw(document.Pages[i], context.CancellationToken);
    }

    private static void Draw(PdfPage page, CancellationToken cancellationToken)
    {
        double scale = Math.Min(1, Side / Math.Max(page.Width, page.Height));
        PixelBuffer picture;
        try
        {
            picture = page.Render(new PdfRenderOptions { Scale = scale }, cancellationToken);
        }
        catch (FileFormatException)
        {
            return;
        }

        using (picture)
        {
            int width = Math.Max(1, (int)Math.Ceiling(page.Width * scale)),
                height = Math.Max(1, (int)Math.Ceiling(page.Height * scale));
            if (picture.Width != width || picture.Height != height)
                throw new InvalidOperationException($"{picture.Width}x{picture.Height}, not {width}x{height}.");
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<byte> row = picture.GetRow(0, y);
                for (int x = 0; x < width; x++)
                {
                    if (row[(x * 4) + 3] != 255)
                        throw new InvalidOperationException($"The pixel at {x}, {y} is clear.");
                }
            }
        }
    }
}
