using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Parsing.Tokens;
using Xunit;

namespace Darkraise.Tests.Html;

/// <summary>
/// The parser makes the trees and the tokens that the tests of web-platform-tests and html5lib say
/// (<c>conformance/html</c>).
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
    private const int Tokens = 6_913;

    [Fact]
    public void Documents_and_fragments_become_the_trees_of_the_standard()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        var failures = new List<string>();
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
                    actual = Normalize(context is null ? Show(HtmlParser.Parse(data)) : ShowFragment(data, context));
                if (actual != expected)
                    failures.Add($"{file} {context}\n{data}\n--- expected\n{expected}\n--- actual\n{actual}");
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} differ:\n{string.Join("\n\n", failures.Take(5))}");
        Assert.Equal(Trees, count);
    }

    [Fact]
    public void Text_becomes_the_tokens_of_the_standard()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        var failures = new List<string>();
        int count = 0;
        foreach ((string file, string text) in Read(".test"))
        {
            using JsonDocument document = JsonDocument.Parse(text);
            foreach (JsonElement test in document.RootElement.GetProperty("tests").EnumerateArray())
            {
                bool isEscaped = test.TryGetProperty("doubleEscaped", out JsonElement escaped) && escaped.GetBoolean();
                string input = Unescape(test.GetProperty("input").GetString()!, isEscaped);
                if (input.Contains("<?"))
                    continue;
                string expected = Join(test.GetProperty("output").EnumerateArray().Select(one => Show(one, isEscaped))),
                    last = test.TryGetProperty("lastStartTag", out JsonElement tag) ? tag.GetString()! : "";
                string[] states = test.TryGetProperty("initialStates", out JsonElement all)
                    ? all.Deserialize<string[]>()!
                    : ["Data state"];
                foreach (string state in states)
                {
                    // A script always has the name of one.
                    if (state == "Script data state" && last != "script")
                        continue;
                    count++;
                    string actual = Join(ReadTokens(input, state, last));
                    if (actual != expected)
                        failures.Add($"{file} [{state}] {JsonSerializer.Serialize(input)}\n  {expected}\n  {actual}");
                }
            }
        }

        Assert.True(failures.Count == 0, $"{failures.Count} differ:\n{string.Join('\n', failures.Take(10))}");
        Assert.Equal(Tokens, count);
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

        return Show(HtmlParser.ParseFragmentInto(data, context));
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
                    string language = element.Namespace switch
                    {
                        HtmlNamespace.Svg => "svg ",
                        HtmlNamespace.MathMl => "math ",
                        _ => "",
                    };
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

    // -------------------------------------------------------------------------
    // Tokens
    // -------------------------------------------------------------------------

    private static IEnumerable<string> ReadTokens(string input, string state, string last)
    {
        string start = (last.Length == 0 ? "" : $"<{last}>") + (state == "CDATA section state" ? "<svg><![CDATA[" : "");
        var tokenizer = new HtmlTokenizer(start + input) { AllowsCData = state == "CDATA section state" };
        int skipped = start.Count(character => character == '>');
        if (skipped == 0)
            tokenizer.TextKind = KindOf(state);
        foreach (HtmlToken token in tokenizer.Tokenize())
        {
            if (skipped > 0)
            {
                skipped--;
                tokenizer.TextKind = KindOf(state);
                continue;
            }

            yield return token switch
            {
                TextToken text => "'" + text.Text,
                CommentToken comment => $"[comment {comment.Data}]",
                EndTagToken tag => $"[/{tag.TagName}]",
                StartTagToken tag => ShowTag(tag.TagName, tag.Attributes, tag.IsSelfClosing),
                DoctypeToken type => $"[doctype {type.Name} {type.PublicId ?? "-"} {type.SystemId ?? "-"} {!type.ForceQuirks}]",
                _ => "",
            };
        }
    }

    private static HtmlTextKind KindOf(string state) =>
        state switch
        {
            "PLAINTEXT state" => HtmlTextKind.Plain,
            "RCDATA state" => HtmlTextKind.Escapable,
            "RAWTEXT state" => HtmlTextKind.Raw,
            "Script data state" => HtmlTextKind.Script,
            _ => HtmlTextKind.Data,
        };

    private static string Show(JsonElement token, bool isEscaped)
    {
        string Text(int index) => Unescape(token[index].GetString() ?? "-", isEscaped);
        return token[0].GetString() switch
        {
            "Character" => "'" + Text(1),
            "Comment" => $"[comment {Text(1)}]",
            "EndTag" => $"[/{Text(1)}]",
            "StartTag" => ShowTag(
                Text(1),
                token[2]
                    .EnumerateObject()
                    .ToDictionary(one => Unescape(one.Name, isEscaped), one => Unescape(one.Value.GetString()!, isEscaped)),
                token.GetArrayLength() > 3
            ),
            _ => $"[doctype {token[1].GetString()} {Text(2)} {Text(3)} {token[4].GetBoolean()}]",
        };
    }

    private static string ShowTag(string name, IReadOnlyDictionary<string, string> attributes, bool isSelfClosing) =>
        $"[{name}{string.Concat(attributes.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => $" {one.Key}={one.Value}"))}{(isSelfClosing ? "/" : "")}]";

    // Text is one piece, however many tokens it came in.
    private static string Join(IEnumerable<string> tokens)
    {
        var output = new StringBuilder();
        bool isText = false;
        foreach (string token in tokens.Where(one => one.Length > 0))
        {
            bool isMore = token[0] == '\'';
            output.Append(isMore && isText ? token[1..] : token);
            isText = isMore;
        }

        return output.ToString();
    }

    private static string Unescape(string text, bool isEscaped) =>
        isEscaped
            ? Escape()
                .Replace(
                    text,
                    match =>
                        ((char)int.Parse(match.ValueSpan[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString()
                )
            : text;

    [GeneratedRegex(@"\\u[0-9A-Fa-f]{4}")]
    private static partial Regex Escape();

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
