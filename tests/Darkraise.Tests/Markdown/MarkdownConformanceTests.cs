using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Markdown;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Xunit;

namespace Darkraise.Tests.Markdown;

/// <summary>
/// The examples of the CommonMark and the GitHub Flavored Markdown specifications, and the tests of cmark and cmark-gfm,
/// give the HTML that stands beside them (<c>conformance/markdown</c>).
/// </summary>
[Trait("Category", "Conformance")]
public sealed class MarkdownConformanceTests
{
    private const string Asset = "conformance.markdown";
    private const string Archive = "cases/markdown.zip";

    // What GitHub's program does beside its specification: it filters some tags of HTML, for which there is the sanitizer
    // here, writes strong text in strong text once, and knows notes at the foot of a page.
    private static readonly string[] s_other =
    [
        "__foo, __bar__, baz__",
        "__foo __bar__ baz__",
        "____foo__ bar__",
        "**foo **bar****",
        "foo******bar",
        "****foo****",
        "____foo____",
        "<strong> <title> <style> <em>",
        "This is <xmp> not okay",
        "This shouldn't crash everything",
        "[^",
    ];

    [Theory]
    [InlineData("cmark/spec.txt", 652, 0)]
    [InlineData("cmark/regression.txt", 23, 0)]
    [InlineData("cmark/smart_punct.txt", 16, 0)]
    [InlineData("gfm/spec.txt", 672, 10)]
    [InlineData("gfm/extensions.txt", 30, 5)]
    public void Examples_give_their_html(string file, int count, int others)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        bool isGitHub = file.StartsWith("gfm/", StringComparison.Ordinal);
        List<(string Kind, string Markdown, string Html)> examples = Read(file);
        var failures = new List<string>();
        int skipped = 0;
        foreach ((string kind, string markdown, string html) in examples)
        {
            if (isGitHub && s_other.Any(one => markdown.Contains(one, StringComparison.Ordinal)))
            {
                skipped++;
                continue;
            }

            var options = new MarkdownOptions
            {
                UseGitHubExtensions = isGitHub && (kind.Length > 0 || file.EndsWith("extensions.txt", StringComparison.Ordinal)),
                UseSmartPunctuation = file.EndsWith("smart_punct.txt", StringComparison.Ordinal),
            };
            string actual = MarkdownDocument
                .Parse(markdown, options)
                .ToHtml(new MarkdownHtmlOptions { RawHtml = MarkdownRawHtml.Keep });
            if (Normalize(actual) != Normalize(html))
                failures.Add($"{markdown}\n--- expected\n{html}\n--- actual\n{actual}");
        }

        Assert.True(failures.Count == 0, $"{failures.Count} differ:\n{string.Join("\n\n", failures.Take(5))}");
        Assert.Equal((count, others), (examples.Count, skipped));
    }

    // The boxes of tasks have their attributes in another order in either project of GitHub's.
    private static string Normalize(string html) =>
        html.Replace(
                "<input type=\"checkbox\" checked=\"\" disabled=\"\" />",
                "<input checked=\"\" disabled=\"\" type=\"checkbox\">"
            )
            .Replace("<input type=\"checkbox\" disabled=\"\" />", "<input disabled=\"\" type=\"checkbox\">");

    private static List<(string Kind, string Markdown, string Html)> Read(string file)
    {
        const string Fence = "````````````````````````````````";
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        using var reader = new StreamReader(archive.GetEntry(file)!.Open(), Encoding.UTF8);
        var examples = new List<(string, string, string)>();
        string? kind = null;
        StringBuilder markdown = new(),
            html = new();
        StringBuilder part = markdown;
        while (reader.ReadLine() is { } line)
        {
            if (kind is null)
            {
                if (!line.StartsWith(Fence + " example", StringComparison.Ordinal))
                    continue;
                kind = line[(Fence.Length + " example".Length)..].Trim();
                markdown.Clear();
                html.Clear();
                part = markdown;
            }
            else if (line == Fence)
            {
                examples.Add((kind, markdown.ToString(), html.ToString()));
                kind = null;
            }
            else if (line == "." && part == markdown)
                part = html;
            else
                part.Append(line.Replace('→', '\t')).Append('\n');
        }

        return examples;
    }

    private static string PathOf(string file) => VerificationAssets.Path($"conformance/markdown/{file}");
}
