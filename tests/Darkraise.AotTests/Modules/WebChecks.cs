using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;

namespace Darkraise.AotTests.Modules;

internal static class WebChecks
{
    // A data: URI sheet (read by the default loader on the background queue), a network script, an ignored property, a
    // data: URI PNG (red then blue) and an inline svg whose link to the network is removed before it is drawn.
    private const string Page = """
        <!DOCTYPE html><html><head>
        <link rel=stylesheet href="data:text/css;base64,I2EgeyB3aWR0aDogNzBweDsgaGVpZ2h0OiAyMHB4OyBiYWNrZ3JvdW5kOiByZWQgfQ==">
        <script src="https://cdn.example.com/app.js"></script>
        <style>body { margin: 0; transition: color 1s }</style>
        </head><body><div id=a></div>
        <img id=png src="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAYAAAD0In+KAAAAEUlEQVR4nGP4z8Dwn4Hh/38AD/kD/Wj/froAAAAASUVORK5CYII=">
        <svg id=icon width=4 height=4 fill=red><image href="https://cdn.example.com/x.png" width=1 height=1 /></svg>
        </body></html>
        """;

    // A script that builds and queries nodes, leaves a timer and an animation frame, and ends with an error.
    private const string ScriptedPage = """
        <!DOCTYPE html><html><body><ul id=list></ul><p id=out></p>
        <script>
        const list = document.getElementById('list'), out = document.getElementById('out');
        for (const name of ['a', 'b', 'c']) { const li = document.createElement('li'); li.append(name); list.appendChild(li); }
        out.textContent = [list.children.length, document.querySelectorAll('li').length, list.textContent].join();
        setTimeout(() => list.lastChild.remove(), 10);
        requestAnimationFrame(t => out.append(' frame ' + t));
        null.x;
        </script></body></html>
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new(
                "Web",
                "A page loads its data: URI sheet through the host's background queue, lays out and paints, scrolls, hit-tests,"
                    + " decodes its PNG to sRGB BGRA, draws its inline svg without its network link, and reports what it blocked",
                Page_loads_and_reports
            )
        );
        checks.Add(
            new(
                "Web/Bindings",
                "A page's script builds, queries and paints nodes, its animation frame and timer run on the host's clock, and"
                    + " its error is reported where it stands",
                Scripts_change_the_page
            )
        );
        checks.Add(
            new(
                "Web/Bindings",
                "A script reads and changes attributes, styles, fields, storage and geometry, and copies once a key was pressed",
                Elements_answer_a_script
            )
        );
    }

    private static void Scripts_change_the_page(CheckContext context)
    {
        var host = new ManualWebHost();
        var options = new WebPageOptions
        {
            TextMeasurer = new FontFileTextMeasurer(FontFile.Load(FontSamples.TrueType).Faces[0]),
        };
        using WebPage page = WebPage.Create(options, host);
        Task<WebLoadResult> load = page.LoadHtml(ScriptedPage, AppContext.BaseDirectory);
        host.RunUntilIdle();
        context.Require(load.IsCompletedSuccessfully, $"load ended {load.Status}");
        string[] Texts(DisplayList? frame) => [.. frame?.Items.OfType<TextRunItem>().Select(run => run.Text) ?? []];

        string[] first = Texts(page.Update());
        context.Require(
            first.Contains("3,3,abc") && first.Contains(" frame 0") && first.Contains("c"),
            $"the first frame painted [{string.Join("|", first)}]"
        );
        context.Require(page.NextWake == TimeSpan.FromMilliseconds(10), $"the timer is due at {page.NextWake}");
        host.Advance(TimeSpan.FromMilliseconds(10));
        string[] later = Texts(page.Update());
        context.Require(
            !later.Contains("c") && later.Contains("b") && page.NextWake is null,
            $"after the timer [{string.Join("|", later)}]"
        );
        string[] items = [.. page.Report.Items.Select(item => $"{item.Kind} {item.Message} {item.Location}")];
        context.Require(
            items is ["Script TypeError: Cannot read properties of null (reading 'x') 8:6"],
            $"report [{string.Join("; ", items)}]"
        );
    }

    // Element members, a handler attribute compiled in its element's scope, a field and the clipboard, natively.
    private static void Elements_answer_a_script(CheckContext context)
    {
        var host = new ManualWebHost();
        var options = new WebPageOptions
        {
            TextMeasurer = new FontFileTextMeasurer(FontFile.Load(FontSamples.TrueType).Faces[0]),
        };
        using WebPage page = WebPage.Create(options, host);
        page.LoadHtml(ElementPage, AppContext.BaseDirectory);
        host.RunUntilIdle();
        string[] items = [.. page.Report.Items.Select(item => item.Message)];
        context.Require(items.Length == 0, $"report [{string.Join("; ", items)}]");
        string expected = "card on|7|color: blue; width: 40px;|40|rgb(0, 0, 255)|<b>x</b>|typed|k 1|a|d";
        context.Require(host.Alerts is [var said] && said == expected, $"the script said [{string.Join("|", host.Alerts)}]");
        page.Update();
        page.DispatchKey(new WebKeyEvent("a"));
        host.Advance(TimeSpan.FromMilliseconds(5));
        page.Update();
        context.Require(host.ClipboardText == "copied", $"the clipboard holds '{host.ClipboardText}'");
    }

    private const string ElementPage = """
        <!doctype html><html><body><div id="d" class="card" style="color: red" onclick="return id"></div><input id="i"><select id="s"><option>a</select>
        <script>
        const d = document.getElementById('d'), i = document.getElementById('i');
        d.classList.add('on');
        d.dataset.count = 7;
        d.style.color = 'BLUE';
        d.style.width = '40px';
        d.innerHTML = '<b>x</b>';
        i.value = 'typed';
        localStorage.k = 1;
        alert([d.className, d.getAttribute('data-count'), d.style.cssText, d.offsetWidth, getComputedStyle(d).color,
          d.innerHTML, i.value, Object.keys(localStorage) + ' ' + localStorage.length,
          document.getElementById('s').value, d.onclick()].join('|'));
        setTimeout(() => navigator.clipboard.writeText('copied'), 5);
        </script></body></html>
        """;

    private static void Page_loads_and_reports(CheckContext context)
    {
        var host = new ManualWebHost();
        var options = new WebPageOptions
        {
            TextMeasurer = new FontFileTextMeasurer(FontFile.Load(FontSamples.TrueType).Faces[0]),
            SvgRasterizer = new RecordingRasterizer(),
        };
        using WebPage page = WebPage.Create(options, host);
        Task<WebLoadResult> load = page.LoadHtml(Page, AppContext.BaseDirectory);
        context.Require(!load.IsCompleted, "the sheet was read before the host ran its background queue");
        host.RunUntilIdle();
        context.Require(load.IsCompletedSuccessfully && load.Result.IsLoaded, $"load ended {load.Status}");

        DisplayList? frame = page.Update();
        FillItem? fill = frame?.Items.OfType<FillItem>().FirstOrDefault(item => item.Element?.Id == "a");
        context.Require(fill is { Bounds.Width: 70, Bounds.Height: 20 }, $"#a filled at {fill?.Bounds}");
        context.Require(page.HitTest(10, 10)?.Id == "a", "the hit test missed #a");
        context.Require(!page.ScrollBy(0, 10), "a page shorter than its viewport scrolled");

        host.RunUntilIdle();
        frame = page.Update();
        ImageItem? png = frame?.Items.OfType<ImageItem>().FirstOrDefault(item => item.Element?.Id == "png");
        WebImageFrame? pixels = png is null ? null : page.Images!.FrameOf(png);
        byte[] bgra = pixels?.Pixels.ToArray() ?? [];
        context.Require(
            pixels is { Width: 2, Height: 1 } && bgra is [0, 0, 255, 255, 255, 0, 0, 255, ..],
            $"the PNG decoded to {pixels?.Width}x{pixels?.Height} [{string.Join(", ", bgra.Take(8))}]"
        );
        ImageItem? icon = frame?.Items.OfType<ImageItem>().FirstOrDefault(item => item.Element?.Id == "icon");
        string drawn = RecordingRasterizer.Last ?? "";
        context.Require(
            icon is not null && page.Images!.StateOf(icon) == WebImageState.Shown,
            $"the inline svg is {(icon is null ? "missing" : page.Images!.StateOf(icon))}"
        );
        context.Require(
            drawn.Contains("fill=\"rgb(255, 0, 0)\"", StringComparison.Ordinal)
                && !drawn.Contains("cdn", StringComparison.Ordinal),
            $"the rasterizer was given {drawn}"
        );

        string[] items = [.. page.Report.Items.Select(item => $"{item.Severity} {item.Kind} {item.Message}")];
        context.Require(
            items
                is [
                    "NotShown Network Blocked script https://cdn.example.com/app.js (network access is off)",
                    "NotShown Network Inline SVG: the reference https://cdn.example.com/x.png removed.",
                    "Ignored Css transition has no effect.",
                ],
            $"report [{string.Join("; ", items)}]"
        );
    }

    // Records the document it was last given and draws a transparent buffer.
    private sealed class RecordingRasterizer : ISvgRasterizer
    {
        internal static string? Last { get; private set; }

        public IReadOnlySet<string> SupportedElements { get; } = new HashSet<string> { "svg", "image" };

        public PixelBuffer Rasterize(
            ReadOnlyMemory<byte> document,
            SvgDocumentInfo info,
            SvgRasterRequest request,
            CancellationToken cancellationToken = default
        )
        {
            Last = System.Text.Encoding.UTF8.GetString(document.Span);
            return PixelBuffer.Allocate(request.Width, request.Height, SvgDocument.PixelFormat);
        }
    }
}
