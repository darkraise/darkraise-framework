using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Sanitizing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>html-parse</c> target: the input's first byte picks how the rest, read as UTF-8, is parsed (<c>selector %
/// 5</c>: a document, or a fragment in a <c>div</c>, a table row or a <c>template</c>), and the result is written back
/// as markup; with 4 it is made harmless, and what is left must be. Tree construction runs with <see cref="HtmlParserOptions.RethrowInternalErrors"/>, so an exception the
/// parser would skip with its token is a finding.
/// </summary>
/// <remarks>
/// The parser never throws for malformed markup, so any exception is a crash. A node costs up to about 500 bytes of
/// allocation (its token, attribute dictionaries, name strings and its share of the markup written back), and markup
/// can make far more nodes than bytes: after the 42 formatting elements the parser keeps active, every <c>&lt;p&gt;x</c>
/// reopens all of them. The default cap of 1,000,000 nodes would pass the 256 MiB <c>HeapCeiling</c>, so the target
/// parses under <see cref="MaxNodes"/>: under the default, measured in Debug, an <c>&lt;i&gt;</c> every three bytes
/// allocated 182 MB and <c>&lt;p&gt;&lt;b&gt;x&lt;/p&gt;</c> repeated 246 MB.
/// </remarks>
public static class HtmlParseTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the parser.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The node cap the target parses under, below the default so the heap ceiling covers it.</summary>
    public const int MaxNodes = 300_000;

    /// <summary>The most that is sanitized.</summary>
    public const int MaxSanitizedBytes = 16_384;

    // Not a field: FuzzTargets.All would initialize it before SharpFuzz maps its trace memory.
    private static HtmlParserOptions Options => new() { MaxNodes = MaxNodes, RethrowInternalErrors = true };

    private static readonly string[] Contexts = ["div", "tr", "template"];

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "html-parse",
            ["Darkraise.Text.Html"],
            [
                "src/Darkraise/Text/Html/Core",
                "src/Darkraise/Text/Html/Parsing",
                "src/Darkraise/Text/Html/Serialization",
                "src/Darkraise/Text/Html/Sanitizing",
                "src/Darkraise/Text/Html/HtmlConstants.cs",
                "src/Darkraise/Text/Html/HtmlEntities.cs",
                "src/Darkraise/Text/Html/HtmlEntities.g.cs",
                "src/Darkraise/Text/Html/HtmlException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/HtmlParseTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/HarmlessHtml.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "html-parse.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        int mode = input.Span[0] % 5;
        string markup = Encoding.UTF8.GetString(input.Span[1..]);
        context.MarkIdentifyDone();

        if (mode == 4)
        {
            // The sanitizer has the parser's own cap of nodes, and what it writes is parsed again.
            if (input.Length <= MaxSanitizedBytes)
                HarmlessHtml.Check(HtmlSanitizer.Default.Sanitize(markup));
            return;
        }

        HtmlNode result;
        if (mode == 0)
        {
            result = HtmlParser.Parse(markup, Options, context.CancellationToken);
        }
        else
        {
            var host = HtmlParser.Parse("<table><tr></tr></table><div></div><template></template>");
            var element = host.GetElementsByTagName(Contexts[mode - 1])[0];
            result = HtmlParser.ParseFragmentInto(markup, element, Options, context.CancellationToken);
        }

        _ = result.ToString();
    }
}
