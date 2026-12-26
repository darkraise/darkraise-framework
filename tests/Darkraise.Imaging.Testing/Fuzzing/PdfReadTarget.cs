using Darkraise.Pdf;
using Darkraise.Pdf.Objects;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>pdf-read</c> target: the whole input is a PDF file. Its pages are looked up, and every object is read and every
/// stream unpacked, as far as filters that make no pictures go.
/// </summary>
public static class PdfReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    // The user's password of the encrypted seeds that need one.
    private const string Password = "h\u00f4tel";

    // Made when it is first used: the fuzzer's own memory is not there yet when the targets are listed.
    private static readonly Lazy<PdfLimits> Limits = new(() =>
        new PdfLimits
        {
            MaxStructureBytes = 1 << 23,
            MaxStreamBytes = 1 << 20,
            MaxPages = 1_000,
        }
    );

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "pdf-read",
            ["Darkraise.Pdf"],
            [
                "src/Darkraise/Pdf",
                "src/Darkraise/IO/Compression/LzwDecoder.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PdfReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 22, IdentifyBudget: 1 << 25, BufferBudget: 1 << 27, HeapCeiling: 1 << 28),
            "pdf-read.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using PdfDocument document = Open(input, context.CancellationToken);
        context.MarkIdentifyDone();
        PdfFile file = document.File;
        var work = new PdfWork(1 << 24, "streams");
        foreach (int number in file.Numbers)
        {
            PdfObject value = file.Load(number);
            if (!ReferenceEquals(value, file.Load(number)))
                throw new InvalidOperationException($"Object {number} was read twice.");
            if (value is PdfReference)
                throw new InvalidOperationException($"Object {number} is a reference.");
            if (value is not PdfStream stream)
                continue;
            try
            {
                stream.Decode(work, Limits.Value.MaxStreamBytes, context.CancellationToken);
            }
            catch (FileFormatException) { }
        }

        for (int i = 0; i < document.Pages.Count; i++)
            CheckPage(document.Pages[i], i);
    }

    private static PdfDocument Open(ReadOnlyMemory<byte> input, CancellationToken cancellationToken)
    {
        var options = new PdfOpenOptions { Limits = Limits.Value };
        try
        {
            return PdfDocument.Open(input, options, cancellationToken);
        }
        catch (PdfPasswordException)
        {
            return PdfDocument.Open(input, options with { Password = Password }, cancellationToken);
        }
    }

    private static void CheckPage(PdfPage page, int index)
    {
        PdfRectangle paper = page.MediaBox,
            shown = page.CropBox;
        bool isInside =
            shown.Left >= paper.Left && shown.Right <= paper.Right && shown.Bottom >= paper.Bottom && shown.Top <= paper.Top;
        if (page.Index != index || paper.IsEmpty || shown.IsEmpty || !isInside)
            throw new InvalidOperationException($"Page {index} has the paper {paper} and shows {shown}.");
        if (page.Rotation is not (0 or 90 or 180 or 270))
            throw new InvalidOperationException($"Page {index} is turned by {page.Rotation} degrees.");
    }
}
