using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Css;
using Darkraise.Layout.Text;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>web-page</c> target: the small languages that a page brings beside its markup, style sheets and scripts. The first
/// byte picks one (<c>selector % 7</c>): a form's body in parts, an XML document, an image's candidates with the hashes of a file,
/// markup that a script writes, import maps, an XPath expression over a document, and a script's value that is cloned. The last
/// two run in a page, as its scripts reach them.
/// </summary>
/// <remarks>
/// A page goes on whatever these say, so any exception is a finding, and so is a fault that the page reports for its scripts.
/// The other findings are broken promises: what was read and is written reads as the same again, markup in pieces is the markup
/// in one piece, and a name that a script imported keeps its meaning.
/// </remarks>
public static class WebPageTarget
{
    /// <summary>A longer input returns at once.</summary>
    public const int MaxInputBytes = 262_144;

    /// <summary>The most of an expression with its document, and of a value, that a page is made for.</summary>
    public const int MaxPageBytes = 16_384;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "web-page",
            ["Darkraise.Web", "Darkraise.Scripting.Runtime"],
            [
                "src/Darkraise/Web/ImageCandidates.cs",
                "src/Darkraise/Web/ImportMaps.cs",
                "src/Darkraise/Web/SubresourceIntegrity.cs",
                "src/Darkraise/Web/Bindings/DomBindings.XPath.cs",
                "src/Darkraise/Web/Bindings/DomXPath.cs",
                "src/Darkraise/Web/Bindings/MultipartReader.cs",
                "src/Darkraise/Web/Bindings/WebAddress.cs",
                "src/Darkraise/Web/Bindings/WrittenMarkup.cs",
                "src/Darkraise/Web/Bindings/XmlDocumentReader.cs",
                "src/Darkraise/Web/Bindings/XmlMarkup.cs",
                "src/Darkraise/Web/Bindings/XPathTexts.cs",
                "src/Darkraise/Web/FormSubmissionBody.cs",
                "src/Darkraise/Scripting/Runtime/Realm.Cloning.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/WebPageTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/WebRun.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            // The picture of an svg that a script puts into its page.
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 536_870_912),
            "web-page.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        ReadOnlyMemory<byte> rest = input[1..];
        switch (input.Span[0] % 7)
        {
            case 0:
                Parts(rest);
                break;
            case 1:
                Xml(Encoding.UTF8.GetString(rest.Span));
                break;
            case 2:
                Images(WebRun.Lines(rest.Span));
                break;
            case 3:
                Written(Encoding.UTF8.GetString(rest.Span));
                break;
            case 4:
                Imports(WebRun.Lines(rest.Span));
                break;
            case 5 when rest.Length <= MaxPageBytes:
                Find(Encoding.UTF8.GetString(rest.Span));
                break;
            case 6 when rest.Length <= MaxPageBytes:
                Clone(Encoding.UTF8.GetString(rest.Span));
                break;
        }
    }

    // A content type up to the first line feed, then the body.
    private static void Parts(ReadOnlyMemory<byte> input)
    {
        int end = input.Span.IndexOf((byte)'\n');
        if (end < 0 || MultipartReader.BoundaryOf(Encoding.UTF8.GetString(input.Span[..end])) is not { } boundary)
            return;
        if (MultipartReader.Read(input[(end + 1)..], boundary) is not { } parts)
            return;
        // Written as a form does, whose own boundary stands in nothing here, and whose fields have no type.
        const string Own = "----WebKitFormBoundaryAAAAAAAAAAAAAAAA";
        if (input.Span.IndexOf(Encoding.ASCII.GetBytes(Own)) >= 0)
            return;
        var body = new FormSubmissionBody(Encoding.UTF8, int.MaxValue);
        List<FormEntry> entries =
        [
            .. parts.Select(part => new FormEntry(part.Name, part.FileName ?? "", new FormFile("text/plain", part.Content))),
        ];
        body.WriteMultipart(entries, Own);
        List<MultipartReader.Part>? again = MultipartReader.Read(body.Bytes, Own);
        WebRun.Promise(again?.Count == parts.Count, "A form has other parts when it is written again.");
        for (int i = 0; i < parts.Count; i++)
            WebRun.Promise(
                FormLines(again![i].Name) == FormLines(parts[i].Name)
                    && again[i].FileName == (parts[i].FileName ?? "")
                    && again[i].Content.Span.SequenceEqual(parts[i].Content.Span),
                "A part differs when it is written again."
            );
    }

    private static string FormLines(string name) => name.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static void Xml(string markup)
    {
        var kind = new InertDocument("application/xml", "about:blank");
        HtmlDocument document = XmlDocumentReader.Read(markup, kind, out bool isWhole);
        string written = XmlMarkup.Outer(document);
        WebRun.Promise(
            isWhole || document.DescendantElements().Any(element => element.LocalName == "parsererror"),
            "An error is not told."
        );
        if (!isWhole)
            return;
        HtmlDocument again = XmlDocumentReader.Read(written, kind, out bool isWholeAgain);
        WebRun.Promise(isWholeAgain, "What was written is not read.");
        WebRun.Promise(XmlMarkup.Outer(again) == written, "A document differs when it is written again.");
    }

    // The lines are srcset, sizes, media, type and integrity.
    private static void Images(string[] lines)
    {
        string Line(int index) => index < lines.Length ? lines[index] : "";

        HtmlDocument document = HtmlDocument.Parse("<picture><source><img src=a.png></picture>");
        HtmlElement source = document.GetElementsByTagName("source")[0];
        HtmlElement image = document.GetElementsByTagName("img")[0];
        foreach (HtmlElement element in new[] { source, image })
        {
            element.SetAttribute("srcset", Line(0));
            element.SetAttribute("sizes", Line(1));
        }
        source.SetAttribute("media", Line(2));
        source.SetAttribute("type", Line(3));
        image.SetAttribute("loading", "lazy");
        foreach (float ratio in (float[])[1, 2.5f])
        {
            var media = new CssMedia
            {
                ViewportWidth = 800,
                ViewportHeight = 600,
                DevicePixelRatio = ratio,
            };
            ImageChoice choice = ImageCandidates.Choose(image, media, 320);
            WebRun.Promise(choice == ImageCandidates.Choose(image, media, 320), "An image chooses in two ways.");
            WebRun.Promise(choice.Source is not null, "An image with a source has none.");
            WebRun.Promise(float.IsFinite(choice.Density) && choice.Density >= 0, "An image has an impossible density.");
        }

        byte[] file = Encoding.UTF8.GetBytes(Line(0));
        string integrity = Line(4);
        string own = $"sha512-{Convert.ToBase64String(SHA512.HashData(file))}";
        WebRun.Promise(SubresourceIntegrity.Matches($"{integrity} {own}", file), "A file does not match its own hash.");
        file = [.. file, 1];
        WebRun.Promise(
            SubresourceIntegrity.Matches(integrity, file) == SubresourceIntegrity.Matches($"{integrity} sha1-x", file),
            "A hash that is not known changes what matches."
        );
        WebRun.Promise(
            SubresourceIntegrity.Matches(integrity, file) || SubresourceIntegrity.HasHash(integrity),
            "A file is refused for no hash."
        );
    }

    private static void Written(string markup)
    {
        var whole = new WrittenMarkup(null);
        whole.Add(markup);
        var pieces = new WrittenMarkup(null);
        foreach (char c in markup)
            pieces.Add(c.ToString());
        WebRun.Promise(whole.IsWhole == pieces.IsWhole, "Markup that is written in pieces ends elsewhere.");
        bool isWhole = whole.IsWhole;
        WebRun.Promise(whole.Take() == markup && whole.Text.Length == 0, "What is written is not what is taken.");
        if (!isWhole)
            return;
        whole.Add("<b>");
        WebRun.Promise(!whole.IsWhole, "An open element is none.");
        whole.Add("</b>");
        WebRun.Promise(whole.IsWhole, "An element that ended is open.");
    }

    // Two maps and, behind them, the names that a script imports.
    private static void Imports(string[] lines)
    {
        const string From = "https://site.test/app/";
        var engine = new ScriptEngine();
        var maps = new ImportMaps();
        string[] names = lines.Length > 2 ? lines[2..] : ["a"];
        // Each is compared with each rule.
        if (names.Length > 100)
            return;
        Add(lines[0]);
        ModuleAddress[] before = [.. names.Select(name => maps.Resolve(name, From))];
        if (lines.Length > 1)
            Add(lines[1]);
        for (int i = 0; i < names.Length; i++)
        {
            ModuleAddress after = maps.Resolve(names[i], From);
            WebRun.Promise(after.Address is null != after.Refusal is null, "A name stands for nothing, and nobody says why.");
            WebRun.Promise(before[i].Address is null || before[i] == after, "A name that was imported has another meaning.");
            _ = after.Address is { } address ? maps.IntegrityOf(address) : null;
        }

        void Add(string text)
        {
            ScriptResult result = engine.RunTask(() =>
            {
                maps.Add(engine.Realm, text, From, _ => { });
                return JsValue.Undefined;
            });
            _ = result.Error?.ToString();
        }
    }

    /// <summary>
    /// Evaluates an expression, up to the first line feed, over the document behind it, which is XML where it starts as that, and
    /// gives what the page says: nothing when its script ended before.
    /// </summary>
    public static string Find(string text)
    {
        int end = text.IndexOf('\n');
        string markup = end < 0 ? "<p id=a class='b c'>1<b>2</b></p><p>x</p>" : text[(end + 1)..];
        bool isXml = markup.StartsWith("<?", StringComparison.Ordinal);
        string found = InPage(
            $$"""
            var d = new DOMParser().parseFromString({{Literal(markup)}}, '{{(isXml ? "text/xml" : "text/html")}}');
            function all() {
              var said = [];
              for (var kind = 0; kind < 10; kind++)
                try {
                  var r = d.evaluate({{Literal(end < 0 ? text : text[..end])}}, d, null, kind, null), type = r.resultType;
                  said.push(type == 1 ? r.numberValue : type == 2 ? r.stringValue : type == 3 ? r.booleanValue
                    : type < 6 ? count(r) : type < 8 ? r.snapshotLength : !!r.singleNodeValue);
                } catch (e) { said.push(e.name); }
              return said.join();
            }
            function count(r) { var i = 0; while (r.iterateNext()) i++; return i; }
            alert('same ' + (all() === all()));
            """
        );
        WebRun.Promise(found is "" or "true", "An expression finds something else the second time.");
        return found;
    }

    /// <summary>Clones the value of a script's expression, and gives what the page says: nothing when that cannot be.</summary>
    public static string Clone(string text)
    {
        string same = InPage(
            $$"""
            var clone = structuredClone, value = clone(given);
            function show(v, in_) {
              if (typeof v != 'object' || v === null) return typeof v + String(v) + (Object.is(v, -0) ? '-' : '');
              if (in_.includes(v)) return 'again' + in_.indexOf(v);
              in_.push(v);
              var s = Object.prototype.toString.call(v);
              if (v instanceof Map || v instanceof Set) return s + [...v].map(x => show(x, in_));
              if (v instanceof ArrayBuffer) return s + new Uint8Array(v);
              return s + (v instanceof Date ? +v : v instanceof RegExp ? String(v) + v.lastIndex : '')
                + Object.keys(v).map(k => k + ':' + show(v[k], in_));
            }
            alert('same ' + (show(value, []) === show(clone(value), [])));
            """,
            // So that it stays one script.
            $"var given = (\n{text.Replace("</", "<\\/").Replace("<!--", "<\\!--")}\n);"
        );
        WebRun.Promise(same is "" or "true", "A clone is not what was cloned.");
        return same;
    }

    // What a script says in its alert; nothing when it was stopped before.
    private static string InPage(string script, string before = "")
    {
        // The clock of the page goes on with its work, so that what a page may take ends here too.
        var host = new ManualWebHost { AdvancePerCheck = TimeSpan.FromMilliseconds(2) };
        string said = "";
        // The script of an input can show what it likes.
        host.AlertShown = text => said = text.StartsWith("same ", StringComparison.Ordinal) ? text[5..] : said;
        using WebPage page = WebPage.Create(new WebPageOptions { TextMeasurer = NoMeasurer.Instance }, host);
        _ = page.LoadHtml($"<!doctype html><script>{before}</script><script>{script}</script>", AppContext.BaseDirectory);
        for (int i = 0; i < 3; i++)
        {
            host.RunUntilIdle();
            page.Update();
        }
        foreach (PageReportItem item in page.Report.Items)
            WebRun.Promise(!item.Message.Contains("InternalError", StringComparison.Ordinal), item.Message);
        return said;
    }

    private static string Literal(string text) => $"\"{JsonEncodedText.Encode(text)}\"";

    // The pages here show no text.
    private sealed class NoMeasurer : ITextMeasurer
    {
        internal static readonly NoMeasurer Instance = new();

        public FontHandle ResolveFont(FontQuery query) => new(1);

        public FontLineMetrics GetMetrics(FontHandle font) => new() { Ascent = 12, Descent = 4 };

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            metrics = GetMetrics(font);
            for (int i = 0; i <= text.Length; i++)
                caretOffsets[i] = i * 8;
        }
    }
}
