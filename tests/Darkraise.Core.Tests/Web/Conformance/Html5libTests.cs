using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Tests.Web.Conformance;

// html5lib-tests, the shared test set of HTML parsers, at the commit tools/webview/conformance_suites.py pins. Parse
// errors are not compared: the parser reports none.
[Trait("Category", "Webview")]
public sealed class Html5libTests
{
    private const string Set = "tests/assets/verification/webview/html5lib";

    private const string CData = "<![CDATA[";

    private static readonly Lazy<HashSet<string>> Expected = new(() =>
        ExpectedFailures.Read(RepositoryFiles.Path($"{Set}/expected-failures.txt"))
    );

    public static TheoryData<string> TreeFiles => Files("tree-construction");

    public static TheoryData<string> TokenizerFiles => Files("tokenizer");

    [Theory]
    [MemberData(nameof(TreeFiles))]
    public void Trees_are_built_as_the_suite_says(string file)
    {
        Dictionary<string, string> failures = [];
        foreach (TreeCase test in TreeCase.Read(File.ReadAllText(RepositoryFiles.Path($"{Set}/{file}"))))
        {
            string expected = TreeDump.WithForeignNamesAsParsed(test.Document);
            foreach (bool scripts in test.Scripts is { } only ? [only] : new[] { false, true })
            {
                string actual = Build(test, scripts);
                if (actual == expected)
                    continue;
                failures[$"{file}:{test.Line}"] = $"{test.Data}\nexpected\n{expected}\nactual\n{actual}";
                break;
            }
        }
        Check(file, failures);
    }

    [Theory]
    [MemberData(nameof(TokenizerFiles))]
    public void Tokens_are_read_as_the_suite_says(string file)
    {
        Dictionary<string, string> failures = [];
        using JsonDocument suite = JsonDocument.Parse(File.ReadAllBytes(RepositoryFiles.Path($"{Set}/{file}")));
        int number = 0;
        foreach (JsonElement test in suite.RootElement.GetProperty("tests").EnumerateArray())
        {
            number++;
            bool escaped = test.TryGetProperty("doubleEscaped", out JsonElement flag) && flag.GetBoolean();
            string input = Text(test.GetProperty("input"), escaped);
            string? last = test.TryGetProperty("lastStartTag", out JsonElement tag) ? tag.GetString() : null;
            string[] states = test.TryGetProperty("initialStates", out JsonElement given)
                ? [.. given.EnumerateArray().Select(s => s.GetString()!)]
                : ["Data state"];
            foreach (string state in states)
            {
                (string context, string renamed) = Context(state, last);
                string expected = Rename(Describe(test.GetProperty("output"), escaped));
                string actual = Tokens(context, Rename(input));
                if (actual != expected)
                    failures[$"{file}:{number}"] = $"{state} {input}\nexpected\n{expected}\nactual\n{actual}";

                string Rename(string text) =>
                    renamed.Length == 0 ? text : text.Replace(last!, renamed, StringComparison.OrdinalIgnoreCase);
            }
        }
        Check(file, failures);
    }

    [Fact]
    public void Every_expected_failure_names_a_file_of_the_suite()
    {
        HashSet<string> files =
        [
            .. Directory.GetFiles(RepositoryFiles.Path(Set), "*.*", SearchOption.AllDirectories).Select(Name),
        ];

        Assert.Empty(Expected.Value.Where(id => !files.Contains(id[..id.LastIndexOf(':')])));
    }

    private static TheoryData<string> Files(string folder) =>
        [.. Directory.GetFiles(RepositoryFiles.Path($"{Set}/{folder}")).Select(Name).Order(StringComparer.Ordinal)];

    private static string Name(string path) =>
        Path.GetRelativePath(RepositoryFiles.Path(Set), path).Replace(Path.DirectorySeparatorChar, '/');

    private static void Check(string file, Dictionary<string, string> failures) =>
        ExpectedFailures.Check(
            file,
            Expected.Value.Where(id => id.StartsWith(file + ":", StringComparison.Ordinal)).ToHashSet(),
            failures
        );

    private static HtmlParserOptions Options(bool scripts) =>
        new()
        {
            BrowserLineBreaks = true,
            RunsScripts = scripts,
            RethrowInternalErrors = true,
        };

    private static string Build(TreeCase test, bool scripts)
    {
        if (test.Fragment is not { } fragment)
            return TreeDump.Of(HtmlParser.Parse(test.Data, Options(scripts)));
        string name = fragment[(fragment.IndexOf(' ') + 1)..];
        HtmlElement context = new(name)
        {
            IsSvg = fragment.StartsWith("svg ", StringComparison.Ordinal),
            IsMathMl = fragment.StartsWith("math ", StringComparison.Ordinal),
        };
        new HtmlDocument().AppendChild(context);
        return TreeDump.Of(HtmlParser.ParseFragmentInto(test.Data, context, Options(scripts)));
    }

    // The tokenizer enters a raw state only behind the start tag that calls for it. The suite pairs every state with xmp,
    // so where that is not such a tag, the case is read with another name of the same length.
    private static (string Context, string Renamed) Context(string state, string? last) =>
        state switch
        {
            "Data state" => ("", ""),
            "CDATA section state" => (CData, ""),
            "RCDATA state" when last is null or "textarea" => ("<textarea>", ""),
            "RCDATA state" => ("<title>", "title"),
            "RAWTEXT state" => ("<xmp>", ""),
            "Script data state" => ("<script>", last is null or "script" ? "" : "script"),
            "PLAINTEXT state" => ("<plaintext>", ""),
            _ => throw new InvalidDataException(state),
        };

    private static string Tokens(string context, string input)
    {
        StringBuilder text = new();
        StringBuilder characters = new();
        bool skip = context.Length > 0 && context != CData;
        HtmlTokenizer tokenizer = new(context + input, Options(scripts: true)) { InForeignContent = () => context == CData };
        foreach (HtmlToken token in tokenizer.Tokenize())
        {
            if (skip)
            {
                skip = false;
                continue;
            }
            if (token is TextToken run)
            {
                characters.Append(run.Text);
                continue;
            }
            Flush(text, characters);
            switch (token)
            {
                case StartTagToken start:
                    Tag(text, start.TagName, start.Attributes, start.IsSelfClosing);
                    break;
                case EndTagToken end:
                    text.Append("end ").Append(end.TagName).Append('\n');
                    break;
                case CommentToken comment:
                    text.Append("comment ").Append(comment.Data).Append('\n');
                    break;
                case DoctypeToken type:
                    Doctype(text, type.Name, type.PublicId, type.SystemId, !type.ForceQuirks);
                    break;
            }
        }
        Flush(text, characters);
        return text.ToString();
    }

    private static string Describe(JsonElement output, bool escaped)
    {
        StringBuilder text = new();
        StringBuilder characters = new();
        foreach (JsonElement token in output.EnumerateArray())
        {
            string kind = token[0].GetString()!;
            if (kind == "Character")
            {
                characters.Append(Text(token[1], escaped));
                continue;
            }
            Flush(text, characters);
            switch (kind)
            {
                case "StartTag":
                    Tag(
                        text,
                        Text(token[1], escaped),
                        token[2]
                            .EnumerateObject()
                            .Select(a => KeyValuePair.Create(Unescape(a.Name, escaped), Text(a.Value, escaped))),
                        token.GetArrayLength() > 3 && token[3].GetBoolean()
                    );
                    break;
                case "EndTag":
                    text.Append("end ").Append(Text(token[1], escaped)).Append('\n');
                    break;
                case "Comment":
                    text.Append("comment ").Append(Text(token[1], escaped)).Append('\n');
                    break;
                case "DOCTYPE":
                    Doctype(text, Optional(token[1]), Optional(token[2]), Optional(token[3]), token[4].GetBoolean());
                    break;
            }
        }
        Flush(text, characters);
        return text.ToString();

        string? Optional(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : Text(value, escaped);
    }

    private static void Flush(StringBuilder text, StringBuilder characters)
    {
        if (characters.Length == 0)
            return;
        text.Append("text ").Append(characters).Append('\n');
        characters.Clear();
    }

    private static void Tag(StringBuilder text, string name, IEnumerable<KeyValuePair<string, string>> attributes, bool closed)
    {
        text.Append("start ").Append(name).Append(closed ? " /\n" : "\n");
        foreach ((string key, string value) in attributes.OrderBy(a => a.Key, StringComparer.Ordinal))
            text.Append("  ").Append(key).Append('=').Append(value).Append('\n');
    }

    private static void Doctype(StringBuilder text, string? name, string? publicId, string? systemId, bool correct) =>
        text.Append(CultureInfo.InvariantCulture, $"doctype {name} [{publicId ?? "none"}] [{systemId ?? "none"}] {correct}\n");

    private static string Text(JsonElement value, bool escaped) => Unescape(value.GetString()!, escaped);

    // doubleEscaped cases write what JSON text cannot hold, such as half a surrogate pair, as a backslash, u and digits.
    private static string Unescape(string text, bool escaped)
    {
        if (!escaped)
            return text;
        StringBuilder result = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 5 < text.Length && text[i + 1] == 'u')
            {
                result.Append(
                    (char)ushort.Parse(text.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
                );
                i += 5;
            }
            else
                result.Append(text[i]);
        }
        return result.ToString();
    }

    private sealed record TreeCase(int Line, string Data, string? Fragment, bool? Scripts, string Document)
    {
        public static IEnumerable<TreeCase> Read(string text)
        {
            string[] lines = text.Split('\n');
            int at = 0;
            while (at < lines.Length)
            {
                if (lines[at] != "#data")
                {
                    at++;
                    continue;
                }
                int line = at + 1;
                string data = Section(until: "#errors");
                string? fragment = null;
                bool? scripts = null;
                while (lines[at] != "#document")
                {
                    if (lines[at] == "#document-fragment")
                        fragment = lines[at + 1];
                    else if (lines[at] is "#script-on" or "#script-off")
                        scripts = lines[at] == "#script-on";
                    at++;
                }
                yield return new TreeCase(line, data, fragment, scripts, Section(until: "#data").TrimEnd('\n'));

                string Section(string until)
                {
                    int start = ++at;
                    while (at < lines.Length && lines[at] != until)
                        at++;
                    return string.Join('\n', lines[start..at]);
                }
            }
        }
    }
}
