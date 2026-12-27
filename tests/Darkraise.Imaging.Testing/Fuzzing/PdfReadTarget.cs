using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Text;
using Darkraise.Pdf.Writing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>pdf-read</c> target: the whole input is a PDF file. Its pages are looked up, every object is read and every
/// stream unpacked, as far as filters that make no pictures go, and the text of its first pages, its bookmarks and its
/// attachments are read.
/// </summary>
public static class PdfReadTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    // Pages of one small file mostly share what they show.
    private const int MaxTextPages = 4;

    // The user's password of the encrypted seeds that need one.
    private const string Password = "h\u00f4tel";

    // Made when it is first used: the fuzzer's own memory is not there yet when the targets are listed.
    private static readonly Lazy<PdfLimits> Limits = new(() =>
        new PdfLimits
        {
            MaxStructureBytes = 1 << 23,
            MaxStreamBytes = 1 << 20,
            MaxContentBytes = 1 << 23,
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
        for (int i = 0; i < Math.Min(document.Pages.Count, MaxTextPages); i++)
            CheckText(document.Pages[i], context.CancellationToken);
        CheckOutline(document.GetOutline(context.CancellationToken), document.Pages.Count);
        foreach (PdfAttachment attachment in document.GetAttachments(context.CancellationToken))
        {
            try
            {
                attachment.Read(context.CancellationToken);
            }
            catch (FileFormatException) { }
        }

        CheckWriting(document, context.CancellationToken);
        CheckCopying(document, context.CancellationToken);
        CheckForm(document, context.CancellationToken);
        CheckAnnotations(document, context.CancellationToken);
    }

    // What is added to a file is there afterwards, and so are the pages it had.
    private static void CheckWriting(PdfDocument document, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        try
        {
            using var writer = PdfWriter.Append(document, output, cancellationToken: cancellationToken);
            if (document.Pages is [var first, ..])
                writer.DrawOn(first).AddLink(new RectD(0, 0, 10, 10), 0);
            writer.AddPage(100, 100).AddLink(new RectD(0, 0, 10, 10), document.Pages.Count);
            writer.TurnPage(0, 90);
            writer.Bookmarks.Add(new PdfBookmark("New", 0));
            writer.Attach("new", new byte[] { 1 });
            writer.Finish();
        }
        catch (FileFormatException)
        {
            return;
        }

        using PdfDocument written = Open(output.ToArray(), cancellationToken);
        if (written.IsRepaired || written.Pages.Count != document.Pages.Count + 1)
            throw new InvalidOperationException(
                $"Of {document.Pages.Count} pages and a new one {written.Pages.Count} were written."
            );
        if (!written.GetAttachments(cancellationToken).Any(one => one.Name == "new"))
            throw new InvalidOperationException("What was attached is not there.");
    }

    // Copies of the first pages are read as the pages are.
    private static void CheckCopying(PdfDocument document, CancellationToken cancellationToken)
    {
        const int MostPages = 3;
        if (document.Pages.Count == 0)
            return;
        using var output = new MemoryStream();
        PdfPage[] pages = [.. document.Pages.Take(MostPages)];
        try
        {
            using var writer = new PdfWriter(output, cancellationToken: cancellationToken);
            writer.AddPages(pages);
            writer.MovePage(pages.Length - 1, 0);
            writer.Finish();
        }
        catch (FileFormatException)
        {
            return;
        }

        using PdfDocument written = Open(output.ToArray(), cancellationToken);
        if (written.IsRepaired || written.Pages.Count != pages.Length)
            throw new InvalidOperationException($"Of {pages.Length} copied pages {written.Pages.Count} were written.");
        PdfPage last = pages[^1],
            copy = written.Pages[0];
        if (!IsNear(copy.CropBox, last.CropBox) || copy.Rotation != last.Rotation)
            throw new InvalidOperationException("A copied page has another size.");
    }

    // Numbers are written with ten decimals.
    private static bool IsNear(PdfRectangle one, PdfRectangle other) =>
        IsNear(one.Left, other.Left)
        && IsNear(one.Bottom, other.Bottom)
        && IsNear(one.Right, other.Right)
        && IsNear(one.Top, other.Top);

    private static bool IsNear(double one, double other) => Math.Abs(one - other) <= 1e-9 * Math.Max(1, Math.Abs(other));

    // A page has a new note behind those it had, and one that is taken off is gone.
    private static void CheckAnnotations(PdfDocument document, CancellationToken cancellationToken)
    {
        const string Words = "A new note";
        // A page that the document has twice would get the note twice.
        if (document.Pages is not [var first, ..] || document.Pages.Skip(1).Any(page => page.Dictionary == first.Dictionary))
            return;
        IReadOnlyList<PdfAnnotation> before;
        byte[] noted,
            bare;
        try
        {
            before = first.GetAnnotations(cancellationToken);
            var note = new PdfMarkup
            {
                Kind = PdfAnnotationKind.Highlight,
                Areas = [new RectD(1, 1, 10, 10)],
                Text = Words,
            };
            noted = Append(document, writer => writer.DrawOn(first).AddAnnotation(note), cancellationToken);
            bare = Append(
                document,
                writer =>
                {
                    foreach (PdfAnnotation one in before)
                        writer.RemoveAnnotation(one);
                },
                cancellationToken
            );
        }
        catch (FileFormatException)
        {
            return;
        }

        using PdfDocument more = Open(noted, cancellationToken),
            fewer = Open(bare, cancellationToken);
        IReadOnlyList<PdfAnnotation> after = more.Pages[0].GetAnnotations(cancellationToken);
        if (after.Count != before.Count + 1 || after[^1].Text != Words)
            throw new InvalidOperationException($"Of {before.Count} notes and a new one {after.Count} are there.");
        if (fewer.Pages[0].GetAnnotations(cancellationToken).Count != 0)
            throw new InvalidOperationException("A note that was taken off is there.");
    }

    // Fields have the values they were given, and a flat form has none.
    private static void CheckForm(PdfDocument document, CancellationToken cancellationToken)
    {
        const int MostFields = 20;
        byte[] filled,
            flat;
        var values = new Dictionary<string, string>();
        try
        {
            if (document.GetForm(cancellationToken) is not { } form)
                return;
            filled = Append(
                document,
                writer =>
                {
                    foreach (PdfField field in form.Fields.Take(MostFields))
                    {
                        string? value = field.Kind switch
                        {
                            PdfFieldKind.Text => "1",
                            PdfFieldKind.DropDown or PdfFieldKind.ListBox when field.Options.Count > 0 => field.Options[^1].Value,
                            PdfFieldKind.CheckBox or PdfFieldKind.RadioButtons => field
                                .Places.Select(place => place.State)
                                .LastOrDefault(state => state is not null),
                            _ => null,
                        };
                        // Two fields of one name and other kinds cannot be told apart.
                        if (string.IsNullOrEmpty(value) || !form.TryGetField(field.Name, out PdfField? named) || named != field)
                            continue;
                        try
                        {
                            writer.SetField(field, value);
                            values[field.Name] = value;
                        }
                        catch (MalformedFileException) { }
                    }
                },
                cancellationToken
            );
            flat = Append(document, writer => writer.FlattenForm(), cancellationToken);
        }
        catch (FileFormatException)
        {
            return;
        }
        // The file's fonts have not every character, and there is no other here.
        catch (InvalidOperationException error)
            when (error.Message.Contains(nameof(PdfWriter.FieldFont), StringComparison.Ordinal))
        {
            return;
        }

        using PdfDocument written = Open(filled, cancellationToken);
        PdfForm? after = written.GetForm(cancellationToken);
        if (written.IsRepaired || written.Pages.Count != document.Pages.Count)
            throw new InvalidOperationException($"Of {document.Pages.Count} pages {written.Pages.Count} are in the filled file.");
        foreach ((string name, string value) in values)
        {
            if (after is null || !after.TryGetField(name, out PdfField? field) || field.Value != value)
                throw new InvalidOperationException($"The field '{name}' has not the value '{value}'.");
        }

        using PdfDocument plain = Open(flat, cancellationToken);
        if (plain.IsRepaired || plain.Pages.Count != document.Pages.Count)
            throw new InvalidOperationException($"Of {document.Pages.Count} pages {plain.Pages.Count} are in the flat file.");
        if (plain.GetForm(cancellationToken) is { Fields.Count: > 0 })
            throw new InvalidOperationException("A flat file has a form.");
    }

    private static byte[] Append(PdfDocument document, Action<PdfWriter> write, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        using var writer = PdfWriter.Append(document, output, cancellationToken: cancellationToken);
        write(writer);
        writer.Finish();
        return output.ToArray();
    }

    private static void CheckText(PdfPage page, CancellationToken cancellationToken)
    {
        PdfPageText text;
        IReadOnlyList<PdfTextBlock> blocks;
        try
        {
            text = page.GetText(cancellationToken);
            blocks = text.GetBlocks(cancellationToken);
        }
        catch (FileFormatException)
        {
            return;
        }

        int at = 0;
        foreach (PdfCharacter character in text.Characters)
        {
            // A hyphen at the end of a line is no part of the text.
            int length = character.Origin == PdfCharacterOrigin.LineEndHyphen ? 0 : character.Value.Utf16SequenceLength;
            if (character.TextIndex < at || character.TextIndex + length > text.Text.Length)
                throw new InvalidOperationException($"A character lies at {character.TextIndex} of the text, after {at}.");
            at = character.TextIndex + length;
        }

        // Reading order moves text, and must not lose or repeat any.
        int shown = text.Characters.Count(character => !Rune.IsWhiteSpace(character.Value)),
            laidOut = blocks
                .SelectMany(block => block.Lines)
                .SelectMany(line => line.Words)
                .Sum(word => word.Text.EnumerateRunes().Count(rune => !Rune.IsWhiteSpace(rune)));
        if (shown != laidOut)
            throw new InvalidOperationException($"The page shows {shown} characters, and its blocks have {laidOut}.");
    }

    private static void CheckOutline(IReadOnlyList<PdfOutlineItem> items, int pages)
    {
        foreach (PdfOutlineItem item in items)
        {
            if (item.Destination is { } destination && (uint)destination.PageIndex >= (uint)pages)
                throw new InvalidOperationException($"A bookmark leads to page {destination.PageIndex} of {pages}.");
            CheckOutline(item.Items, pages);
        }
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
