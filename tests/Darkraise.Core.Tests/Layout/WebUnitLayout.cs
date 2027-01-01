using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Layout;

// Lays out a page of tests/assets/verification/webview with the box font, as tools/webview/reference.mjs has Chrome
// do, and compares every element's border box (1 CSS px per edge) and line count with the page's references.
internal static class WebUnitLayout
{
    private const string FontSheet =
        "*, *::before, *::after, *::marker, *::placeholder { font-family: WebBox !important; } * { scroll-behavior: auto !important; }";

    private static readonly Lazy<FontFace> BoxFont = new(() =>
        FontFile.Read(File.ReadAllBytes(RepositoryFiles.Path("tests/assets/verification/webview/WebBox.ttf"))).Faces[0]
    );

    internal static FontFileTextMeasurer Measurer() => new(BoxFont.Value);

    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();

    // An image source's natural size, read from its header as the page runtime will, swapped for EXIF orientations 5-8.
    internal static ImageSize? ImageSize(HtmlElement element, string? directory)
    {
        if (directory is null || element.GetAttributeValue("src") is not { Length: > 0 } src)
            return null;
        string path = Path.GetFullPath(Path.Combine(directory, src));
        if (!File.Exists(path))
            return null;
        using IByteSource source = ByteSource.FromFile(path);
        ImageInfo info = Codecs.Identify(source, extensionHint: Path.GetExtension(path));
        return info.Orientation >= 5 ? new(info.Height, info.Width) : new(info.Width, info.Height);
    }

    internal static (HtmlDocument Document, DocumentLayout Layout) Load(
        string html,
        float width = 1280,
        float height = 800,
        string? directory = null,
        Func<HtmlElement, ImageSize?>? images = null,
        Func<HtmlDocument, DocumentLayout, HtmlElement?>? hover = null,
        ImageSize? background = null,
        double devicePixelRatio = 1,
        ITextMeasurer? measurer = null
    )
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        return (
            document,
            LoadDocument(
                document,
                width,
                height,
                directory,
                images,
                hover: hover,
                background: background,
                devicePixelRatio: devicePixelRatio,
                measurer: measurer
            )
        );
    }

    // Lays out a document built in code, which the parser's depth cap does not reach.
    internal static DocumentLayout LoadDocument(
        HtmlDocument document,
        float width = 1280,
        float height = 800,
        string? directory = null,
        Func<HtmlElement, ImageSize?>? images = null,
        int maxBoxLayouts = LayoutLimits.MaxBoxLayouts,
        Func<HtmlDocument, DocumentLayout, HtmlElement?>? hover = null,
        ImageSize? background = null,
        double devicePixelRatio = 1,
        ITextMeasurer? measurer = null
    )
    {
        HtmlElement style = document.CreateElement("style");
        style.AppendChild(document.CreateTextNode(FontSheet));
        (document.Head ?? document.DocumentElement!).AppendChild(style);
        using var styles = new StyleEngine(
            document,
            new CssMedia
            {
                ViewportWidth = width,
                ViewportHeight = height,
                DevicePixelRatio = devicePixelRatio,
                CanHover = false,
            }
        );
        DocumentLayout Run() =>
            DocumentLayout.Run(
                document,
                styles,
                measurer ?? Measurer(),
                SimpleLineBreaker.Instance,
                width,
                height,
                images ?? (element => ImageSize(element, directory)),
                maxBoxLayouts,
                backgroundSizes: (_, _) => background
            );
        DocumentLayout layout = Run();
        // The element under the pointer, found in the first layout, is hovered for the second.
        if (hover?.Invoke(document, layout) is not { } hovered)
            return layout;
        styles.SetHovered(hovered);
        return Run();
    }

    // Every difference from the reference of more than the tolerance (CSS px per edge), one line each; empty when the page
    // matches.
    internal static List<string> Compare(string page, string variant, float tolerance = 1)
    {
        string file = RepositoryFiles.Path($"tests/assets/verification/webview/{page}.html");
        string html = File.ReadAllText(file);
        using JsonDocument reference = JsonDocument.Parse(
            File.ReadAllText(RepositoryFiles.Path($"tests/assets/verification/webview/{page}.{variant}.boxes.json"))
        );
        JsonElement viewport = reference.RootElement.GetProperty("viewport");
        JsonElement[] steps = Steps(file, variant);
        // A hover step goes first: the pointer at the element's centre, as reference.mjs moves it, before any scroll.
        string? hoverSelector = steps
            .Where(step => step.TryGetProperty("hover", out _))
            .Select(step => step.GetProperty("hover").GetString())
            .LastOrDefault();
        (HtmlDocument document, DocumentLayout layout) = Load(
            html,
            viewport[0].GetSingle(),
            viewport[1].GetSingle(),
            Path.GetDirectoryName(file),
            hover: hoverSelector is null ? null : (d, l) => HitAtCentre(d, l, hoverSelector)
        );
        var differences = new List<string>();
        foreach (JsonElement step in steps)
        {
            if (step.TryGetProperty("hover", out _))
                continue;
            if (step.TryGetProperty("click", out JsonElement click))
            {
                ScrollToFragment(document, layout, click.GetString()!, $"{page} {variant}");
                continue;
            }
            if (!step.TryGetProperty("scroll", out JsonElement scroll))
                throw new NotSupportedException($"{page} {variant}: only scroll, hover and link clicks are replayed: {step}");
            string selector = scroll.GetProperty("selector").GetString()!;
            HtmlElement? target = selector == "page" ? null : document.QuerySelector(selector);
            if (selector != "page" && target is null)
                throw new InvalidOperationException($"{page} {variant}: no element matches {selector}");
            layout.ScrollTo(target, scroll.GetProperty("x").GetSingle(), scroll.GetProperty("y").GetSingle());
        }
        differences.AddRange(Differences(reference.RootElement, document, layout, tolerance));
        return differences;
    }

    // Runs a page's scripts as the page runtime does, replays the variant's steps as reference.mjs has Chrome do, and
    // compares as Compare does. An error of a script is a difference too.
    internal static List<string> CompareScripted(string page, string variant)
    {
        string file = RepositoryFiles.Path($"tests/assets/verification/webview/{page}.html");
        using JsonDocument reference = JsonDocument.Parse(
            File.ReadAllText(RepositoryFiles.Path($"tests/assets/verification/webview/{page}.{variant}.boxes.json"))
        );
        JsonElement viewport = reference.RootElement.GetProperty("viewport");
        var host = new ManualWebHost();
        using WebPage view = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = Measurer(),
                Media = new CssMedia
                {
                    ViewportWidth = viewport[0].GetSingle(),
                    ViewportHeight = viewport[1].GetSingle(),
                    CanHover = false,
                },
                // Boxes need the images' sizes, not their pixels, which a debug build decodes slowly.
                Limits = new WebLimits { MaxImagePixels = 1 },
            },
            host
        );
        string html = File.ReadAllText(file);
        int head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        view.LoadHtml(html.Insert(head, $"<style>{FontSheet}</style>"), Path.GetDirectoryName(file)!);
        Settle(view, host);
        foreach (JsonElement step in Steps(file, variant))
        {
            Replay(view, host, step);
            Settle(view, host);
        }
        List<string> differences =
        [
            .. view
                .Report.Items.Where(item =>
                    item.Kind == PageIssueKind.Script
                    || item.Kind == PageIssueKind.Limit && !item.Message.StartsWith("Image ", StringComparison.Ordinal)
                )
                .Select(item => $"{item.Location}: {item.Message}"),
            .. Differences(reference.RootElement, view.Document!, view.Layout!),
        ];
        return differences;
    }

    // Lets everything the page waits for come: reads, events, frames.
    private static void Settle(WebPage view, ManualWebHost host)
    {
        for (int i = 0; i < 8; i++)
        {
            host.RunUntilIdle();
            view.Update();
        }
    }

    private static void Replay(WebPage view, ManualWebHost host, JsonElement step)
    {
        JsonProperty property = step.EnumerateObject().Single();
        JsonElement value = property.Value;
        switch (property.Name)
        {
            case "hover":
                Move(view, value.GetString()!);
                break;
            case "click":
                (float x, float y) = Move(view, value.GetString()!);
                view.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, x, y, WebPointerButton.Primary));
                view.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, x, y, WebPointerButton.Primary));
                break;
            case "key":
                Press(view, value.GetString()!);
                break;
            case "type":
                Run(view, value, "el.focus(); el.setSelectionRange(el.value.length, el.value.length);");
                foreach (char c in value.GetProperty("text").GetString()!)
                    Press(view, c.ToString());
                break;
            case "range":
                Run(
                    view,
                    value,
                    $"el.value = '{value.GetProperty("value").GetRawText()}'; "
                        + "el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true }));"
                );
                break;
            case "scroll":
                string selector = value.GetProperty("selector").GetString()!;
                view.ScrollTo(
                    selector == "page" ? null : selector,
                    value.GetProperty("x").GetSingle(),
                    value.GetProperty("y").GetSingle()
                );
                break;
            case "advance":
                host.Advance(TimeSpan.FromMilliseconds(value.GetDouble()));
                break;
            default:
                throw new NotSupportedException($"no step {property.Name}");
        }
    }

    private static (float X, float Y) Move(WebPage view, string selector)
    {
        Darkraise.Layout.Painting.DisplayRect box =
            view.BoxOf(selector) ?? throw new InvalidOperationException($"{selector} has no box");
        (float x, float y) = (box.X + box.Width / 2, box.Y + box.Height / 2);
        view.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, x, y));
        return (x, y);
    }

    // A key that types sends its text unless the page took the key.
    private static void Press(WebPage view, string key)
    {
        view.DispatchKey(new WebKeyEvent(key));
        if (key.Length == 1)
            view.DispatchTextInput(key);
        view.DispatchKeyUp(new WebKeyEvent(key));
    }

    private static void Run(WebPage view, JsonElement step, string script)
    {
        string selector = step.GetProperty("selector").GetString()!.Replace("'", "\\'", StringComparison.Ordinal);
        Darkraise.Scripting.ScriptResult result = view.Dom!.Engine.Evaluate(
            $"{{ const el = document.querySelector('{selector}'); {script} }}"
        );
        Assert.Null(result.Error);
    }

    private static List<string> Differences(
        JsonElement reference,
        HtmlDocument document,
        DocumentLayout layout,
        float tolerance = 1
    )
    {
        var differences = new List<string>();
        if (reference.TryGetProperty("scroll", out JsonElement pageScroll))
        {
            float sx = pageScroll[0].GetSingle(),
                sy = pageScroll[1].GetSingle();
            if (Math.Abs(layout.ScrollX - sx) > 1 || Math.Abs(layout.ScrollY - sy) > 1)
                differences.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"page scroll [{layout.ScrollX:0.##}, {layout.ScrollY:0.##}], Chrome [{sx}, {sy}]"
                    )
                );
        }
        foreach (JsonElement expected in reference.GetProperty("elements").EnumerateArray())
        {
            string path = expected.GetProperty("path").GetString()!;
            HtmlElement? element = Find(document, path);
            if (element is null)
            {
                differences.Add($"{path}: not found");
                continue;
            }
            LayoutRect? actual = layout.BorderBox(element);
            JsonElement box = expected.GetProperty("box");
            if (box.ValueKind == JsonValueKind.Null)
            {
                if (actual is not null)
                    differences.Add($"{path}: box {Format(actual.Value)}, Chrome none");
                continue;
            }
            float x = box[0].GetSingle(),
                y = box[1].GetSingle(),
                w = box[2].GetSingle(),
                h = box[3].GetSingle();
            if (actual is not { } a)
                differences.Add($"{path}: no box, Chrome [{x}, {y}, {w}, {h}]");
            else if (
                Math.Abs(a.X - x) > tolerance
                || Math.Abs(a.Y - y) > tolerance
                || Math.Abs(a.Right - (x + w)) > tolerance
                || Math.Abs(a.Bottom - (y + h)) > tolerance
            )
                differences.Add($"{path}: box {Format(a)}, Chrome [{x}, {y}, {w}, {h}]");
            if (expected.TryGetProperty("lines", out JsonElement lines) && layout.LineCount(element) != lines.GetInt32())
                differences.Add($"{path}: {layout.LineCount(element)} lines, Chrome {lines.GetInt32()}");
        }
        return differences;
    }

    // The element hit at the centre of the first element matching the selector.
    private static HtmlElement? HitAtCentre(HtmlDocument document, DocumentLayout layout, string selector)
    {
        HtmlElement target =
            document.QuerySelector(selector) ?? throw new InvalidOperationException($"no element matches {selector}");
        LayoutRect box = layout.BorderBox(target) ?? throw new InvalidOperationException($"{selector} has no box");
        return layout.Paint().HitTest(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    // A click on a link to a fragment: the page scrolls its target's border box top, less its scroll-margin-top, to the
    // top of the viewport (the page runtime's fragment scrolling comes with phase 19).
    private static void ScrollToFragment(HtmlDocument document, DocumentLayout layout, string selector, string name)
    {
        if (
            document.QuerySelector(selector) is not { LocalName: "a" } link
            || link.GetAttributeValue("href") is not ['#', .. var id]
            || document.GetElementById(id) is not { } target
            || layout.BorderBox(target) is not { } box
        )
            throw new NotSupportedException($"{name}: only clicks on links to a fragment are replayed: {selector}");
        layout.ScrollTo(null, layout.ScrollX, layout.ScrollY + box.Y - ScrollMarginTop(layout.Root!, target));
    }

    private static float ScrollMarginTop(LayoutBox root, HtmlElement element)
    {
        LayoutBox box = Boxes(root).First(b => ReferenceEquals(b.Element, element));
        return box.Style.Get(CssProperties.Find("scroll-margin-top")!) is CssNumeric margin
            ? (float)margin.Resolve(box.Style.Lengths, 0)
            : 0;
    }

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => box.Children.SelectMany(Boxes).Prepend(box);

    // The steps of a variant in the page's variants file; none for a variant without steps.
    private static JsonElement[] Steps(string pageFile, string variant)
    {
        string path = Path.ChangeExtension(pageFile, ".variants.json");
        using JsonDocument variants = JsonDocument.Parse(File.ReadAllText(path));
        foreach (JsonElement entry in variants.RootElement.GetProperty("variants").EnumerateArray())
            if (entry.GetProperty("name").GetString() == variant)
                return entry.TryGetProperty("steps", out JsonElement steps)
                    ? [.. steps.EnumerateArray().Select(step => step.Clone())]
                    : [];
        throw new InvalidOperationException($"{path}: no variant {variant}");
    }

    internal static string Report(List<string> differences) =>
        new StringBuilder()
            .AppendJoin('\n', differences.Take(40))
            .Append(differences.Count > 40 ? $"\n… {differences.Count - 40} more" : "")
            .ToString();

    private static string Format(LayoutRect r) =>
        string.Create(CultureInfo.InvariantCulture, $"[{r.X:0.##}, {r.Y:0.##}, {r.Width:0.##}, {r.Height:0.##}]");

    // A reference path: /html[1]/body[1]/div[3] counts an element among its siblings of the same name.
    private static HtmlElement? Find(HtmlDocument document, string path)
    {
        HtmlElement? current = null;
        foreach (string step in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            int bracket = step.IndexOf('[', StringComparison.Ordinal);
            string name = step[..bracket];
            int index = int.Parse(step[(bracket + 1)..^1], CultureInfo.InvariantCulture);
            IEnumerable<HtmlElement> candidates = current is null
                ? document.DocumentElement is { } root
                    ? [root]
                    : []
                : Children(current);
            current = candidates.Where(e => e.LocalName == name).Skip(index - 1).FirstOrDefault();
            if (current is null)
                return null;
        }
        return current;
    }

    private static IEnumerable<HtmlElement> Children(HtmlElement element)
    {
        for (HtmlElement? child = element.FirstElementChild; child is not null; child = child.NextElementSibling)
            yield return child;
    }
}
