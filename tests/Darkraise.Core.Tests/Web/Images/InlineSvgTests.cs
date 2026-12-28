using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using Darkraise.Css;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// D13: inline svg is serialized with each element's computed fill, stroke, stroke-width, opacity and color, sanitized,
// and drawn through the host's rasterizer at its drawn size; SVG files are sanitized before the rasterizer reads them;
// SVG text is reported.
[Trait("Category", "Webview")]
public sealed partial class InlineSvgTests
{
    // What a sheet hides is hidden in the drawing, and a visible part of it is not.
    [Fact]
    public void Inline_svg_is_serialized_with_what_a_style_sheet_hides()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            "<style>.none { display: none } .hidden { visibility: hidden } .shown { visibility: visible }</style>"
                + "<svg width=10 height=10><g id=a class=none /><g id=b class=hidden><rect id=c /><rect id=d class=shown /></g></svg>",
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            string hiding = string.Join(
                ' ',
                System
                    .Text.RegularExpressions.Regex.Matches(
                        rasterizer.Calls.Single().Item1,
                        "id=\"(.)\"|(?:display|visibility)=\"(\\w+)\""
                    )
                    .Select(match => match.Groups[1].Value + match.Groups[2].Value)
            );
            Assert.Equal("a none b hidden c hidden d visible", hiding);
        }
    }

    [Fact]
    public void Inline_svg_is_serialized_with_computed_presentation_values_and_svg_names()
    {
        string html = """
            <style>.warn { fill: orange; stroke: currentColor } svg { color: rgb(0, 0, 255) }</style>
            <svg viewBox="0 0 20 10" width="40" height="20" fill="green" alt="icon">
              <defs><linearGradient id="g" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="red"/></linearGradient></defs>
              <rect class="warn" width="10" height="10" stroke-width="2" opacity="0.5"/>
              <circle cx="15" cy="5" r="4" style="fill: url(#g)"/>
              <text x="1" y="9">label</text>
            </svg>
            """;
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(html, rasterizer);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();

            ImageItem item = Assert.Single(page.Frame!.Items.OfType<ImageItem>());
            Assert.Equal("", item.Source);
            Assert.Equal(WebImageState.Shown, page.Images!.StateOf(item));
            (string document, SvgRasterRequest request) = Assert.Single(rasterizer.Calls);
            Assert.Equal((40, 20), (request.Width, request.Height));
            Assert.StartsWith("<svg xmlns=\"http://www.w3.org/2000/svg\"", document, StringComparison.Ordinal);
            Assert.Contains("viewBox=\"0 0 20 10\"", document, StringComparison.Ordinal);
            Assert.Contains("<linearGradient id=\"g\" gradientUnits=\"userSpaceOnUse\"", document, StringComparison.Ordinal);
            Assert.Contains(
                "fill=\"rgb(255, 165, 0)\" stroke=\"rgb(0, 0, 255)\" stroke-width=\"2px\" opacity=\"0.5\"",
                document,
                StringComparison.Ordinal
            );
            Assert.Contains("<circle cx=\"15\" cy=\"5\" r=\"4\" fill=\"url(#g)\"", document, StringComparison.Ordinal);
            Assert.DoesNotContain("<text", document, StringComparison.Ordinal);
            Assert.Contains(
                page.Report.Items,
                row => row is { Severity: PageIssueSeverity.NotShown, Message: "SVG text is not shown." }
            );
        }
    }

    // The rasterizer reads no style sheet: what one says of a shape's place and size takes the place of its attributes.
    [Fact]
    public void Inline_svg_is_serialized_with_the_geometry_and_the_transforms_of_its_style()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            "<style>#a { width: 25%; x: 0 } #b { r: 3px; transform: translate(1px, 2px) } #c { rx: auto; transform: none }"
                + "#d { transform: rotate(90deg); transform-box: fill-box; transform-origin: 50% 50% } #e { x: 5px } #f { width: 50% }</style>"
                + "<svg width=80 height=40 viewBox='0 0 40 20'><rect id=a x=9 y=1 width=1 height=2 /><circle id=b cx=4 cy=5 r=1 transform='scale(2)' />"
                + "<rect id=c width=1 height=1 rx=1 transform='scale(2)' /><g id=d><rect id=h x=10 width=10 height=20 /></g>"
                + "<use id=e href=#a style='transform: scale(2); transform-box: fill-box' /><svg id=n width=50% height=5><rect id=f height=1 /></svg></svg>",
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            string shapes = string.Join(
                '|',
                System
                    .Text.RegularExpressions.Regex.Matches(rasterizer.Calls.Single().Item1, "<\\w+ id=[^>]*>")
                    .Select(match =>
                        System.Text.RegularExpressions.Regex.Replace(
                            match.Value,
                            " (fill|stroke|stroke-width|opacity|color)=\"[^\"]*\"|[<>\"]",
                            ""
                        )
                    )
            );
            Assert.Equal(
                "rect id=a y=1 height=2 x=0 width=10|circle id=b cx=4 cy=5 r=3 transform=matrix(1 0 0 1 1 2)|rect id=c width=1 height=1|"
                    + "g id=d transform=matrix(0 1 -1 0 25 -5)|rect id=h x=10 width=10 height=20|"
                    + "use id=e href=#a x=5 transform=matrix(2 0 0 2 0 0)|svg id=n width=50% height=5|rect id=f height=1 width=10",
                shapes
            );
            Assert.Contains(
                page.Report.Items,
                row => row.Message == "transform-box: fill-box has no box for an SVG use element."
            );
        }
    }

    [Fact]
    public void A_restyle_that_changes_the_serialization_draws_it_again_and_one_that_does_not_reuses_the_pixels()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load("<svg width='10' height='10'><rect width='10' height='10'/></svg>", rasterizer);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            ImageItem item = page.Frame!.Items.OfType<ImageItem>().Single();
            long version = page.Images!.FrameOf(item)!.Version;

            page.Images.Paint([item]);
            host.RunUntilIdle();
            Assert.Single(rasterizer.Calls);
            Assert.Equal(version, page.Images.FrameOf(item)!.Version);

            page.Document!.QuerySelector("rect")!.SetAttribute("fill", "red");
            page.Images.Paint([item]);
            host.RunUntilIdle();
            Assert.Equal(2, rasterizer.Calls.Count);
            Assert.Contains("fill=\"rgb(255, 0, 0)\"", rasterizer.Calls.Last().Document, StringComparison.Ordinal);
        }
    }

    // Chromium 159 draws the edges of an svg in scale(4) without a soft pixel.
    [Theory]
    [InlineData("scale(4)", 64)]
    [InlineData("scale(3)", 64)]
    [InlineData("scale(1.05)", 32)]
    [InlineData("rotate(20deg)", 16)]
    [InlineData("scale(.4)", 16)]
    public void An_svg_is_rasterized_as_large_as_the_groups_around_it_show_it(string transform, int side)
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            $"<div style='transform:{transform}'><svg width=16 height=16></svg></div>",
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();

            SvgRasterRequest request = Assert.Single(rasterizer.Calls).Request;
            Assert.Equal((side, side), (request.Width, request.Height));
        }
    }

    // At its own size each takes 1,024 bytes, and 4,096 in this group.
    [Theory]
    [InlineData(2_048, 16, 16)]
    [InlineData(5_119, 16, 16)]
    [InlineData(5_120, 32, 16)]
    [InlineData(8_192, 32, 32)]
    public void Svgs_are_magnified_only_while_all_of_them_have_room(long budget, int first, int second)
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            "<div style='transform:scale(2)'><svg width=16 height=16></svg><svg width=16 height=16></svg></div>",
            rasterizer,
            new WebLimits { ImageMemoryBudget = budget }
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            ImageItem[] items = [.. page.Frame!.Items.OfType<ImageItem>()];
            page.Images!.Paint(page.Frame.Items);
            host.RunUntilIdle();

            Assert.Equal([first, second], items.Select(item => page.Images.FrameOf(item)!.Width));
            Assert.Equal(2, rasterizer.Calls.Count);
            Assert.InRange(page.Images.HeldBytes, 1, budget);
            Assert.DoesNotContain(page.Report.Items, row => row.Kind == PageIssueKind.Limit);
        }
    }

    // The drawing it has and the larger one would need 5,120 bytes together.
    [Fact]
    public void An_svg_without_room_for_a_larger_drawing_goes_on_with_the_one_it_has()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            "<svg width=16 height=16></svg>",
            rasterizer,
            new WebLimits { ImageMemoryBudget = 4_500 }
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            ImageItem item = page.Frame!.Items.OfType<ImageItem>().Single();
            for (int i = 0; i < 2; i++)
            {
                page.Images!.Paint([new PushTransformItem(null, Matrix3x2.CreateScale(2)), item, PopItem.Instance]);
                host.RunUntilIdle();
            }

            Assert.Equal(WebImageState.Shown, page.Images!.StateOf(item));
            Assert.Single(rasterizer.Calls);
            Assert.Equal(0, page.Images.IssueCount);
        }
    }

    [Fact]
    public void A_change_while_the_old_drawing_is_rasterized_is_drawn_after_it()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load("<svg width='10' height='10'><rect width='10' height='10'/></svg>", rasterizer);
        using (page)
        {
            page.Update();
            ImageItem item = page.Frame!.Items.OfType<ImageItem>().Single();
            page.Document!.QuerySelector("rect")!.SetAttribute("fill", "red");
            page.Images!.Paint([item]);
            host.RunUntilIdle();
            page.Images.Paint([item]);
            host.RunUntilIdle();

            Assert.Equal(2, rasterizer.Calls.Count);
            Assert.Contains("fill=\"rgb(255, 0, 0)\"", rasterizer.Calls.Last().Document, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_svg_a_script_builds_is_laid_out_and_drawn_and_drawn_again_when_the_script_changes_it()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            """
            <div id=d></div>
            <script>
              const make = (name, attributes, parent) => {
                const e = document.createElementNS("http://www.w3.org/2000/svg", name);
                for (const key in attributes) e.setAttribute(key, attributes[key]);
                parent.appendChild(e);
                return e;
              };
              const svg = make("svg", { viewBox: "0 0 10 10", width: 30, height: 20 }, document.getElementById("d"));
              const rect = make("rect", { width: 5, height: 5, fill: "red" }, svg);
            </script>
            """,
            rasterizer
        );
        using (page)
        {
            Assert.Contains("viewBox=\"0 0 10 10\"", Draw(), StringComparison.Ordinal);
            Assert.Equal((30, 20), (rasterizer.Calls.Last().Request.Width, rasterizer.Calls.Last().Request.Height));

            page.Dom!.Engine.Evaluate("rect.setAttribute('fill', 'blue')");
            Assert.Contains("fill=\"rgb(0, 0, 255)\"", Draw(), StringComparison.Ordinal);

            page.Dom.Engine.Evaluate("make('circle', { r: 3 }, svg)");
            Assert.Contains("<circle r=\"3\"", Draw(), StringComparison.Ordinal);

            page.Dom.Engine.Evaluate("rect.append('changed')");
            Assert.Contains(">changed</rect>", Draw(), StringComparison.Ordinal);

            page.Dom.Engine.Evaluate("svg.setAttribute('width', 60)");
            Draw();
            Assert.Equal((60, 20), (rasterizer.Calls.Last().Request.Width, rasterizer.Calls.Last().Request.Height));
            Assert.Equal(5, rasterizer.Calls.Count);
        }

        string Draw()
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            return rasterizer.Calls.Last().Document;
        }
    }

    // A rasterizer disposed with a job queued, or a drawing API that fails, as Direct2D does.
    [Fact]
    public void A_rasterizer_that_throws_leaves_a_broken_image_and_a_report_row()
    {
        (WebPage page, ManualWebHost host) = Load("<svg width='10' height='10'></svg>", new ThrowingRasterizer());
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();

            Assert.Equal(WebImageState.Broken, page.Images!.StateOf(page.Frame!.Items.OfType<ImageItem>().Single()));
            Assert.Contains(page.Report.Items, row => row.Message == "Inline SVG could not be decoded: the device is gone.");
        }
    }

    [Fact]
    public void Svg_files_are_sanitized_before_the_rasterizer_reads_them()
    {
        using var folder = new TempFolder();
        folder.Write(
            "icon.svg",
            "<!DOCTYPE svg><svg xmlns='http://www.w3.org/2000/svg' width='30' height='15'><image href='https://evil.example/x.png' width='1' height='1'/></svg>"
        );
        string path = folder.Write("page.html", "<img src='icon.svg' alt='icon' style='width: 60px'>");
        var rasterizer = new RecordingRasterizer();
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(Options(rasterizer), host);
        using (page)
        {
            Task<WebLoadResult> load = page.LoadAsync(path);
            host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            page.Update();
            host.RunUntilIdle();
            page.Update();

            ImageItem item = page.Frame!.Items.OfType<ImageItem>().Single();
            Assert.Equal(60, item.Destination.Width);
            Assert.Equal(30, item.Destination.Height);
            (string document, SvgRasterRequest request) = Assert.Single(rasterizer.Calls);
            Assert.Equal((60, 30), (request.Width, request.Height));
            Assert.DoesNotContain("evil", document, StringComparison.Ordinal);
            Assert.DoesNotContain("DOCTYPE", document, StringComparison.Ordinal);
            Assert.Contains(
                page.Report.Items,
                row =>
                    row
                        is {
                            Kind: PageIssueKind.Network,
                            Message: "SVG image icon.svg: the reference https://evil.example/x.png removed."
                        }
            );
        }
    }

    [Fact]
    public void Without_a_rasterizer_svg_is_laid_out_and_reported()
    {
        using var folder = new TempFolder();
        folder.Write("icon.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='30' height='15'/>");
        string path = folder.Write("page.html", "<img src='icon.svg' alt='icon'><svg width='5' height='5'></svg>");
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            Assert.All(
                page.Frame!.Items.OfType<ImageItem>(),
                item => Assert.Equal(WebImageState.NotShown, page.Images!.StateOf(item))
            );
            Assert.Equal(30, page.Frame.Items.OfType<ImageItem>().First().Destination.Width);
            Assert.Contains(page.Report.Items, row => row.Message == "SVG is not shown: the host draws no SVG.");
        }
    }

    [Fact]
    public void Elements_nested_deeper_than_a_page_goes_are_left_out()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            """
            <svg id=s width=10 height=10></svg>
            <script>
              let at = document.getElementById("s");
              for (let i = 0; i < 400; i++) at = at.appendChild(document.createElement("g"));
            </script>
            """,
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            (string document, _) = Assert.Single(rasterizer.Calls);
            Assert.Equal(WebLimits.MaxTreeDepth - 1, document.Split("<g ").Length - 1);
        }
    }

    [Fact]
    public void An_inline_svg_taken_out_of_the_document_is_let_go()
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load("<div></div><script>1</script>", rasterizer);
        using (page)
        {
            long held = 0;
            for (int i = 0; i < 4; i++)
            {
                page.Dom!.Engine.Evaluate(
                    "var kept = document.querySelector('svg');"
                        + "document.querySelector('div').innerHTML = '<svg width=10 height=10></svg>'.repeat(3);"
                );
                page.Update();
                host.RunUntilIdle();
                page.Update();
                if (i == 0)
                    held = page.Images!.HeldBytes;
                Assert.InRange(page.Images!.HeldBytes, 1, held);
            }
            // One put back is drawn anew.
            page.Dom!.Engine.Evaluate("document.querySelector('div').replaceChildren(kept)");
            page.Update();
            host.RunUntilIdle();
            page.Update();
            Assert.Equal(WebImageState.Shown, page.Images!.StateOf(page.Frame!.Items.OfType<ImageItem>().Single()));
            Assert.Equal(held / 3, page.Images.HeldBytes);
        }
    }

    [Fact]
    public void Inline_svgs_leave_room_for_images()
    {
        (WebPage page, ManualWebHost host) = Load(
            string.Concat(Enumerable.Repeat("<svg width=1 height=1></svg>", 4100)) + "<script>var state;</script>",
            new RecordingRasterizer()
        );
        using (page)
        {
            page.Update();
            page.Dom!.Engine.Evaluate(
                "var i = new Image(); i.onload = () => state = 'load'; i.onerror = () => state = 'error';"
                    + "i.src = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7'"
            );
            host.RunUntilIdle();
            page.Update();
            Assert.Equal("load", page.Dom.Engine.Evaluate("state").Value.ToString());
        }
    }

    private static WebPageOptions Options(ISvgRasterizer rasterizer, WebLimits? limits = null) =>
        new()
        {
            TextMeasurer = WebPages.Options().TextMeasurer,
            SvgRasterizer = rasterizer,
            Limits = limits ?? WebLimits.Default,
        };

    private static (WebPage Page, ManualWebHost Host) Load(string html, ISvgRasterizer rasterizer, WebLimits? limits = null)
    {
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(Options(rasterizer, limits), host);
        Task<WebLoadResult> load = page.LoadHtml(html, Path.GetTempPath());
        host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        return (page, host);
    }

    private sealed class ThrowingRasterizer : ISvgRasterizer
    {
        public IReadOnlySet<string> SupportedElements { get; } = new HashSet<string>();

        public PixelBuffer Rasterize(
            ReadOnlyMemory<byte> document,
            SvgDocumentInfo info,
            SvgRasterRequest request,
            CancellationToken cancellationToken = default
        ) => throw new TimeoutException("The device is gone.");
    }

    // Records each document and request, and draws a transparent buffer of the requested size.
    private sealed class RecordingRasterizer : ISvgRasterizer
    {
        internal ConcurrentQueue<(string Document, SvgRasterRequest Request)> Calls { get; } = new();

        public IReadOnlySet<string> SupportedElements { get; } = new HashSet<string> { "svg", "rect", "circle", "image" };

        public PixelBuffer Rasterize(
            ReadOnlyMemory<byte> document,
            SvgDocumentInfo info,
            SvgRasterRequest request,
            CancellationToken cancellationToken = default
        )
        {
            request.Validate();
            Calls.Enqueue((Encoding.UTF8.GetString(document.Span), request));
            return PixelBuffer.Allocate(request.Width, request.Height, SvgDocument.PixelFormat);
        }
    }
}
