using Darkraise.Documents.Djvu.Coding;
using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Content;

/// <summary>The notes of a page: its links, how it is shown, and for the first page what is said about the document.</summary>
internal static class PageNotes
{
    // How much the notes of a page may have together.
    private const int MaxBytes = 1 << 24;

    internal static IEnumerable<Expression> Read(DjvuPage page, CancellationToken cancellationToken)
    {
        long left = Math.Min(MaxBytes, page.Options.MaxPartBytes);
        int expressions = 0;
        foreach (DjvuPart part in page.GetParts().Where(part => part.Name is "ANTa" or "ANTz"))
        {
            byte[] data =
                part.Name == "ANTz" ? BzzDecoder.Decode(part.Read(), left, cancellationToken: cancellationToken) : part.Read();
            left -= data.Length;
            if (left < 0)
                throw new ImageLimitExceededException("The notes on a page of the DjVu file are too long.");
            foreach (Expression note in Expression.Read(data, ref expressions))
                yield return note;
        }
    }
}
