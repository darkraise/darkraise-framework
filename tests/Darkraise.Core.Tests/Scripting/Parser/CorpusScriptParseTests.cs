using Darkraise.Scripting.Parsing;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Scripting.Parser;

// Every inline script of the corpus and the blind pages, as Claude writes them, parses, well inside the nesting cap.
[Trait("Category", "Webview")]
public sealed class CorpusScriptParseTests
{
    public static TheoryData<string> Pages =>
        [
            .. new[] { "pages", "blind" }
                .SelectMany(folder =>
                    Directory
                        .GetFiles(RepositoryFiles.Path($"tests/assets/verification/webview/{folder}"), "*.html")
                        .Select(path => $"{folder}/{Path.GetFileName(path)}")
                )
                .Order(StringComparer.Ordinal),
        ];

    [Theory]
    [MemberData(nameof(Pages))]
    public void Every_inline_script_parses(string page)
    {
        HtmlDocument document = HtmlDocument.Parse(
            File.ReadAllText(RepositoryFiles.Path($"tests/assets/verification/webview/{page}"))
        );
        foreach (HtmlElement script in document.DescendantElements().Where(e => e.LocalName == "script"))
        {
            if (script.GetAttribute("src") is not null || script.GetAttribute("type") is { } type && type != "text/javascript")
                continue;
            ParseResult result = ScriptParser.Parse(script.InnerText);
            Assert.True(result.Error is null, $"{page}: {result.Error}");
            Assert.True(result.Program!.Height <= 64, $"{page}: a script {result.Program.Height} levels deep");
        }
    }
}
