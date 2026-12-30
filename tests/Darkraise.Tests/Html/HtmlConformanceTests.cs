using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Xunit;

namespace Darkraise.Tests.Html;

/// <summary>
/// The parser makes the trees that the tests of web-platform-tests say (<c>conformance/html</c>). The tokens, and the trees
/// with scripts on, are held to html5lib's tests by the web module's <c>Html5libTests</c>.
/// </summary>
/// <remarks>
/// Left out are what runs scripts, processing instructions (a proposal of 2026 no browser has; they are comments here, as
/// they have always been) and <c>selectedcontent</c>, which shows a copy of the option that is chosen.
/// </remarks>
[Trait("Category", "Conformance")]
public sealed partial class HtmlConformanceTests
{
    private const string Asset = "conformance.html";
    private const string Archive = "cases/html.zip";
    private const int Trees = 1_823;

    // The parser follows Chrome 150 in the first two groups. The last two are its own: Chrome reads them as the tests do.
    private static readonly HashSet<string> s_known =
    [
        // Search is a special element here.
        "<!doctype html><a><search>x</a>y",
        "<!doctype html><a><search>x<p>y<a>z",
        "<!doctype html><li>a<search><li>b",
        "<!doctype html><dd>a<search><dt>b",
        "<!doctype html><x><search></x>y",
        // A form stays the only one inside a template that is the context of a fragment.
        "<form><form>",
        "<br>BC<form>D<div>E</form>F</div>G",
        // A template rules out a frameset after it.
        "<head><template></template></head><p><frameset>",
        "<template>x</template><p><frameset>",
        "<head></head><template></template><p><frameset>",
        // What closes a marquee takes its marker along, so that markers cannot pile up.
        "<a><table><marquee></table><a>",
    ];

    private static readonly HtmlParserOptions s_options = new() { BrowserLineBreaks = true };

    [Fact]
    public void Documents_and_fragments_become_the_trees_of_the_standard()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        var failures = new List<string>();
        var known = new HashSet<string>();
        int count = 0;
        foreach ((string file, string text) in Read(".dat"))
        {
            foreach (Dictionary<string, string> test in Tests(text))
            {
                string data = test["data"];
                if (test.ContainsKey("script-on") || data.Contains("<?") || data.Contains("<selectedcontent>"))
                    continue;
                count++;
                test.TryGetValue("document-fragment", out string? context);
                string expected = Normalize(test["document"]),
                    actual = Normalize(context is null ? Show(HtmlParser.Parse(data, s_options)) : ShowFragment(data, context));
                if (actual != expected && s_known.Contains(data))
                    known.Add(data);
                else if (actual != expected)
                    failures.Add($"{file} {context}\n{data}\n--- expected\n{expected}\n--- actual\n{actual}");
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} differ:\n{string.Join("\n\n", failures.Take(5))}");
        Assert.Equal(s_known.Order(), known.Order());
        Assert.Equal(Trees, count);
    }

    // -------------------------------------------------------------------------
    // Trees
    // -------------------------------------------------------------------------

    private static IEnumerable<Dictionary<string, string>> Tests(string text)
    {
        Dictionary<string, string>? test = null;
        string key = "";
        foreach (string line in text.Split('\n'))
        {
            if (line == "#data")
            {
                if (test is not null)
                    yield return Trim(test);
                test = [];
            }

            if (
                line
                is "#data"
                    or "#errors"
                    or "#new-errors"
                    or "#document-fragment"
                    or "#document"
                    or "#script-on"
                    or "#script-off"
                    or "#description"
            )
            {
                key = line[1..];
                test?[key] = "";
            }
            else if (test is not null)
                test[key] += line + "\n";
        }

        yield return Trim(test!);

        static Dictionary<string, string> Trim(Dictionary<string, string> test)
        {
            foreach ((string name, string value) in test)
                test[name] =
                    name == "document" ? value.TrimEnd('\n')
                    : value.Length == 0 ? ""
                    : value[..^1];
            return test;
        }
    }

    private static string ShowFragment(string data, string name)
    {
        HtmlElement context;
        if (name.Split(' ') is [var language, var inner])
        {
            context = (HtmlElement)HtmlParser.Parse($"<{language}><{inner}>").Body!.FirstChild!;
            context = context.FirstElementChild ?? context;
        }
        else
            context = new HtmlDocument().CreateElement(name);

        return Show(HtmlParser.ParseFragmentInto(data, context, s_options));
    }

    private static string Show(HtmlNode root)
    {
        var output = new StringBuilder();
        Show(root, 0, output);
        return output.ToString().TrimEnd('\n');
    }

    private static void Show(HtmlNode parent, int depth, StringBuilder output)
    {
        foreach (HtmlNode node in parent.ChildNodes)
        {
            string start = "| " + new string(' ', depth * 2);
            switch (node)
            {
                case HtmlDocumentType type:
                    string ids = (type.PublicId + type.SystemId).Length == 0 ? "" : $" \"{type.PublicId}\" \"{type.SystemId}\"";
                    output.Append(CultureInfo.InvariantCulture, $"{start}<!DOCTYPE {type.Name}{ids}>\n");
                    break;
                case HtmlElement element:
                    string language =
                        element.IsSvg ? "svg "
                        : element.IsMathMl ? "math "
                        : "";
                    output.Append(CultureInfo.InvariantCulture, $"{start}<{language}{element.LocalName}>\n");
                    foreach (HtmlAttribute attribute in element.Attributes)
                        output.Append(CultureInfo.InvariantCulture, $"{start}  {attribute.Name}=\"{attribute.Value}\"\n");
                    if (element.TemplateContent is { } content)
                    {
                        output.Append(CultureInfo.InvariantCulture, $"{start}  content\n");
                        Show(content, depth + 2, output);
                    }

                    Show(element, depth + 1, output);
                    break;
                case HtmlTextNode text:
                    output.Append(CultureInfo.InvariantCulture, $"{start}\"{text.Text}\"\n");
                    break;
                case HtmlComment comment:
                    output.Append(CultureInfo.InvariantCulture, $"{start}<!-- {comment.Data} -->\n");
                    break;
            }
        }
    }

    // The names of SVG and MathML are in lower case here and prefixes stand as they are written; the order of attributes
    // means nothing.
    private static string Normalize(string tree)
    {
        var lines = new List<string>();
        var attributes = new List<string>();
        foreach (string line in tree.Split('\n').Append(""))
        {
            if (AttributeLine().Match(line) is { Success: true } match)
            {
                string name = match.Value.ToLowerInvariant();
                foreach (string prefix in (string[])["xlink", "xmlns", "xml"])
                    name = name.Replace($"  {prefix} ", $"  {prefix}:");
                attributes.Add(name + line[match.Length..]);
                continue;
            }

            lines.AddRange(attributes.Order(StringComparer.Ordinal));
            attributes.Clear();
            lines.Add(ForeignLine().IsMatch(line) ? line.ToLowerInvariant() : line);
        }

        return string.Join('\n', lines).TrimEnd('\n');
    }

    [GeneratedRegex("""^\|\s+[^\s=<"][^="]*(?==")""")]
    private static partial Regex AttributeLine();

    [GeneratedRegex(@"^\|\s+<(svg|math) ")]
    private static partial Regex ForeignLine();

    private static List<(string Name, string Text)> Read(string extension)
    {
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        var files = new List<(string, string)>();
        foreach (
            ZipArchiveEntry entry in archive.Entries.Where(one => one.FullName.EndsWith(extension, StringComparison.Ordinal))
        )
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            files.Add((entry.FullName, reader.ReadToEnd()));
        }

        return files;
    }

    private static string PathOf(string file) => VerificationAssets.Path($"conformance/html/{file}");
}
