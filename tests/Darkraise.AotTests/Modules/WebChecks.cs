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

    internal static void Register(List<Check> checks) =>
        checks.Add(
            new(
                "Web",
                "A page loads its data: URI sheet through the host's background queue, lays out and paints, scrolls, hit-tests,"
                    + " decodes its PNG to sRGB BGRA, draws its inline svg without its network link, and reports what it blocked",
                Page_loads_and_reports
            )
        );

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
