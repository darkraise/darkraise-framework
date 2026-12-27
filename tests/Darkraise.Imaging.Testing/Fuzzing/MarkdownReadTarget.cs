using System.Text;
using Darkraise.Documents.Markdown;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>markdown-read</c> target: the bits of the input's first byte choose the options, the rest is a document in UTF-8. Any
/// text is a document, whose tree hangs together and whose lines are those of the text; with its HTML cleaned or left out,
/// nothing in the result can run.
/// </summary>
public static class MarkdownReadTarget
{
    /// <summary>A larger document returns before the reader.</summary>
    public const int MaxFileBytes = 32_768;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "markdown-read",
            ["Darkraise.Documents.Markdown", "Darkraise.Text.Html.Sanitizing"],
            [
                "src/Darkraise/Documents/Markdown",
                "src/Darkraise/Text/Html/Sanitizing",
                "tests/Darkraise.Imaging.Testing/Fuzzing/MarkdownReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/HarmlessHtml.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 23, IdentifyBudget: 1 << 28, BufferBudget: 1 << 28, HeapCeiling: 1 << 28),
            "markdown-read.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        byte selector = input.Span[0];
        string text = Encoding.UTF8.GetString(input.Span[1..]);
        MarkdownDocument document = MarkdownDocument.Parse(
            text,
            new MarkdownOptions { UseGitHubExtensions = (selector & 1) == 0, UseSmartPunctuation = (selector & 2) != 0 }
        );
        context.MarkIdentifyDone();
        CheckTree(document.Root, text);
        foreach (MarkdownRawHtml rawHtml in Enum.GetValues<MarkdownRawHtml>())
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            string html = document.ToHtml(new MarkdownHtmlOptions { RawHtml = rawHtml, BreakLines = (selector & 4) != 0 });
            if (rawHtml != MarkdownRawHtml.Keep)
                HarmlessHtml.Check(html);
        }
    }

    private static void CheckTree(MarkdownNode root, string text)
    {
        int lines =
            text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Count(character => character == '\n') + 1;
        var open = new Stack<MarkdownNode>([root]);
        while (open.TryPop(out MarkdownNode? node))
        {
            if (node.Line < 0 || node.EndLine < node.Line || node.EndLine > lines)
                throw new InvalidOperationException($"{node.Kind} is on lines {node.Line} to {node.EndLine} of {lines}.");
            MarkdownNode? last = null;
            foreach (MarkdownNode child in node.Children)
            {
                if (child.Parent != node || child.Previous != last)
                    throw new InvalidOperationException($"{child.Kind} does not know its place in {node.Kind}.");
                last = child;
                open.Push(child);
            }

            if (node.LastChild != last)
                throw new InvalidOperationException($"{node.Kind} ends with another child than it says.");
        }
    }
}
