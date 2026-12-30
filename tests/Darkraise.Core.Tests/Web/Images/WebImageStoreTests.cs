using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// D13 and A4 (asked 4): natural sizes from headers, decodes on the host's background work after the load, sRGB
// conversion, EXIF orientation, animation on the host clock, downsizing to the drawn size, the pixel limit, two decodes
// in flight and the memory budget.
[Trait("Category", "Webview")]
public sealed class WebImageStoreTests
{
    private static readonly string ColourPage = RepositoryFiles.Path(
        "tests/assets/verification/webview/pages/colour-managed.html"
    );

    [Fact]
    public void Natural_sizes_come_from_headers_before_any_decode_and_orientation_swaps_them()
    {
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, ColourPage);
        using (page)
        {
            Assert.NotNull(page.Update());
            Assert.Equal(new LayoutRect(0, 0, 400, 600), Size(page, "EXIF orientation 6"));
            Assert.Equal(new LayoutRect(0, 0, 98, 98), Size(page, "Animated GIF"));
            Assert.Equal(new LayoutRect(0, 0, 400, 300), Size(page, "4000 by 3000 JPEG"));
            // Painted but not decoded yet: every image is loading and draws nothing.
            Assert.All(Images(page), item => Assert.Equal(WebImageState.Loading, page.Images!.StateOf(item)));
            Assert.All(Images(page), item => Assert.Null(page.Images!.FrameOf(item)));
        }
    }

    [Fact]
    public void Decoded_pixels_arrive_after_the_load_and_repaint_the_page()
    {
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, ColourPage);
        using (page)
        {
            Assert.NotNull(page.Update());
            Assert.Null(page.Update());
            host.RunUntilIdle();
            Assert.NotNull(page.Update());
            Assert.All(Images(page), item => Assert.Equal(WebImageState.Shown, page.Images!.StateOf(item)));
        }
    }

    [Fact]
    public void Display_p3_pixels_are_converted_to_srgb_within_two_levels_of_chrome()
    {
        WebImageFrame frame = Decoded(ColourPage, "Display P3 swatches");

        Assert.Equal((400, 300), (frame.Width, frame.Height));
        (int X, int Y, byte R, byte G, byte B)[] probes =
        [
            (100, 75, 255, 0, 0),
            (300, 75, 213, 115, 44),
            (100, 225, 56, 142, 205),
            (300, 225, 90, 204, 71),
        ];
        foreach ((int x, int y, byte r, byte g, byte b) in probes)
        {
            (byte pr, byte pg, byte pb, byte pa) = Pixel(frame, x, y);
            Assert.Equal(255, pa);
            Assert.InRange(Math.Abs(pr - r), 0, 2);
            Assert.InRange(Math.Abs(pg - g), 0, 2);
            Assert.InRange(Math.Abs(pb - b), 0, 2);
        }
    }

    [Fact]
    public void An_exif_rotated_jpeg_is_drawn_upright()
    {
        WebImageFrame frame = Decoded(ColourPage, "EXIF orientation 6");

        Assert.Equal((400, 600), (frame.Width, frame.Height));
        (byte r, _, byte b, _) = Pixel(frame, 200, 10);
        Assert.True(r > 150 && b < 80, $"the top is ({r}, _, {b}), not red");
        (r, _, b, _) = Pixel(frame, 200, 590);
        Assert.True(b > 150 && r < 80, $"the bottom is ({r}, _, {b}), not blue");
    }

    [Theory]
    [InlineData("Animated GIF")]
    [InlineData("Animated WebP")]
    public void Animations_step_on_their_delays_under_the_host_clock(string alt)
    {
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, ColourPage);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            ImageItem item = Item(page, alt);
            // The four frames show 100, 200, 300 and 400 ms each, then the animation starts again.
            int[] expected = [0, 1, 1, 2, 2, 2, 3, 3, 3, 3, 0];
            var seen = new List<int>();
            for (int step = 0; step < expected.Length; step++)
            {
                seen.Add(Spoke(page.Images!.FrameOf(item)!));
                host.Advance(TimeSpan.FromMilliseconds(100));
                page.Update();
                item = Item(page, alt);
            }
            Assert.Equal(expected, seen);
            Assert.NotNull(page.Images!.NextFrameAt);
        }
    }

    // A JBIG2 file of a black page and a white one, each 8 by 8 pixels.
    [Fact]
    public void The_pages_of_a_scan_are_no_animation()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(
            Path.Combine(folder.Path, "scan.jb2"),
            Convert.FromHexString(
                "974A42320D0A1A0A03"
                    + "0000000030000100000013"
                    + "00000008000000080000000000000000440000"
                    + "0000000130000200000013"
                    + "00000008000000080000000000000000400000"
            )
        );
        string path = folder.Write("page.html", "<img src='scan.jb2' alt='scan'>");
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            for (int step = 0; step < 3; step++)
            {
                WebImageFrame frame = page.Images!.FrameOf(Item(page, "scan"))!;
                Assert.Equal((8, 8), (frame.Width, frame.Height));
                Assert.Equal((0, 0, 0, 255), Pixel(frame, 4, 4));
                Assert.Null(page.Images.NextFrameAt);
                host.Advance(TimeSpan.FromMilliseconds(100));
                Assert.Null(page.Update());
            }
        }
    }

    [Fact]
    public void A_frame_change_repaints_and_a_still_page_does_not()
    {
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, ColourPage);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.NotNull(page.Update());
            Assert.Equal(host.Now + TimeSpan.FromMilliseconds(100), page.Images!.NextFrameAt);
            host.Advance(TimeSpan.FromMilliseconds(50));
            Assert.Null(page.Update());
            host.Advance(TimeSpan.FromMilliseconds(50));
            Assert.NotNull(page.Update());
        }
    }

    [Fact]
    public void The_large_jpeg_is_decoded_in_background_work_and_held_at_its_drawn_size()
    {
        var host = new BackgroundFlagHost();
        var loader = new FlagLoader(host);
        WebPage page = WebPage.Create(WebPages.Options(loader), host);
        using (page)
        {
            Task<WebLoadResult> load = page.LoadAsync(ColourPage);
            host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            page.Update();
            host.RunUntilIdle();
            page.Update();

            ImageItem item = Item(page, "4000 by 3000 JPEG");
            WebImageFrame frame = page.Images!.FrameOf(item)!;
            Assert.Equal((400, 300), (frame.Width, frame.Height));
            Assert.NotEmpty(loader.Reads);
            Assert.All(loader.Reads, read => Assert.True(read.InBackground, $"{read.Location} was read on the owner's turn"));
        }
    }

    // The picture has 400 by 200 pixels and is drawn 50 px wide. Chromium 159 draws its stripes with hard edges in a magnified
    // group, for which the pixels it is held at have to be at least as many as it is shown at.
    [Theory]
    [InlineData("none", 50)]
    [InlineData("scale(.5)", 50)]
    [InlineData("rotate(30deg)", 50)]
    [InlineData("scale(1.5)", 100)]
    [InlineData("scale(2)", 100)]
    [InlineData("scale(-1,3)", 200)]
    [InlineData("rotate(30deg) scale(4)", 200)]
    [InlineData("scale(5)", 400)]
    public void A_picture_is_held_as_large_as_the_groups_around_it_show_it(string transform, int width)
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "a.png"), Png(400, 200));
        string path = folder.Write(
            "page.html",
            $"<div style='transform: {transform}'><p style='opacity: .5'>a</p><img src='a.png' alt='a' style='width: 50px'></div>"
        );

        WebImageFrame frame = Decoded(path, "a");

        Assert.Equal((width, width / 2), (frame.Width, frame.Height));
    }

    // An animated scale: 4 has it decoded once more, half of that does not, and at rest it is decoded for its own size, or a
    // quarter of its rows and columns would be all that is drawn.
    [Fact]
    public void A_picture_is_decoded_again_only_where_the_scale_of_its_group_passes_a_power_of_two()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "a.png"), Png(400, 200));
        string path = folder.Write("page.html", "<img src='a.png' alt='a' style='width: 50px'>");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        (WebPage page, _) = WebPages.Load(host, path, loader);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            WebImageStore images = page.Images!;
            ImageItem item = Item(page, "a");
            var seen = new List<(int Width, int Reads)>();
            foreach (float scale in new[] { 1, 1.1f, 1.5f, 2, 2.1f, 3, 4, 3, 2, 1.5f, 1 })
            {
                images.Paint([new PushTransformItem(null, Matrix3x2.CreateScale(scale)), item, PopItem.Instance]);
                Assert.Equal(WebImageState.Shown, images.StateOf(item));
                host.RunUntilIdle();
                int reads = loader.Calls.Count(call => call.Location.EndsWith("a.png", StringComparison.Ordinal));
                seen.Add((images.FrameOf(item)!.Width, reads));
            }

            Assert.Equal(
                [(50, 2), (100, 3), (100, 3), (100, 3), (200, 4), (200, 4), (200, 4), (200, 4), (200, 4), (200, 4), (50, 5)],
                seen
            );
        }
    }

    [Fact]
    public void An_image_of_more_pixels_than_the_limit_is_laid_out_but_not_decoded()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "huge.png"), PngHeader(10_000, 10_000));
        string path = folder.Write("page.html", "<img src='huge.png' alt='huge' style='width: 100px'>");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        (WebPage page, _) = WebPages.Load(host, path, loader);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();

            ImageItem item = Item(page, "huge");
            Assert.Equal(new LayoutRect(0, 0, 100, 100), Size(page, "huge"));
            Assert.Equal(WebImageState.NotShown, page.Images!.StateOf(item));
            Assert.Null(page.Images.FrameOf(item));
            // Read once for its header; never again for a decode.
            Assert.Single(loader.Calls, call => call.Location.EndsWith("huge.png", StringComparison.Ordinal));
            PageReportItem row = Assert.Single(
                page.Report.Items,
                row => row.Message.Contains("huge.png", StringComparison.Ordinal)
            );
            Assert.Equal(
                (
                    PageIssueSeverity.NotShown,
                    PageIssueKind.Limit,
                    "Image huge.png is not shown: it has 100,000,000 pixels, past the limit of 67,108,864."
                ),
                (row.Severity, row.Kind, row.Message)
            );
        }
    }

    [Fact]
    public void At_most_two_decodes_run_at_once()
    {
        var host = new SteppedHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        WebPage page = WebPage.Create(WebPages.Options(loader), host);
        using (page)
        {
            Task<WebLoadResult> load = page.LoadAsync(ColourPage);
            host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            int headerReads = loader.Calls.Count;

            page.Update();
            Assert.Equal(2, host.Pending);
            Assert.Equal(2, page.Images!.DecodesInFlight);
            int most = 0;
            while (host.RunOne())
                most = Math.Max(most, page.Images.DecodesInFlight);
            Assert.InRange(most, 1, 2);
            Assert.Equal(0, page.Images.DecodesInFlight);
            // Five images, each read again for its decode.
            Assert.Equal(headerReads + 5, loader.Calls.Count);
        }
    }

    [Fact]
    public void IsDecoding_holds_while_a_decode_runs_or_waits()
    {
        var host = new SteppedHost();
        WebPage page = WebPage.Create(WebPages.Options(new SpyLoader(LocalResourceLoader.Instance)), host);
        using (page)
        {
            page.LoadAsync(ColourPage);
            host.RunUntilIdle();
            Assert.False(page.Images!.IsDecoding);

            page.Update();
            Assert.True(page.Images.IsDecoding);
            while (host.RunOne()) { }
            Assert.False(page.Images.IsDecoding);
        }
    }

    // It is read first, and decoded only once it is drawn.
    [Fact]
    public void IsDecoding_holds_while_an_image_a_script_asked_for_is_read()
    {
        var host = new SteppedHost();
        using WebPage page = WebPage.Create(WebPages.Options(), host);
        page.LoadHtml("<img><script>1</script>", Path.GetDirectoryName(ColourPage)!);
        host.RunUntilIdle();
        page.Update();
        Assert.False(page.Images!.IsDecoding);

        page.Dom!.Engine.Evaluate("document.querySelector('img').src = '../assets/colour/p3-swatches.jpg'");
        Assert.True(page.Images.IsDecoding);
        while (host.RunOne()) { }
        Assert.False(page.Images.IsDecoding);
    }

    [Fact]
    public void Images_past_the_memory_budget_wait_and_undrawn_ones_are_evicted_first()
    {
        // Each swatch image is 400x300 BGRA: 480,000 bytes. The budget fits two.
        using var folder = new TempFolder();
        string swatches = RepositoryFiles.Path("tests/assets/verification/webview/assets/colour/p3-swatches.jpg");
        for (int i = 0; i < 3; i++)
            File.Copy(swatches, Path.Combine(folder.Path, $"s{i}.jpg"));
        string path = folder.Write("page.html", "<img src='s0.jpg' alt='a'><img src='s1.jpg' alt='b'><img src='s2.jpg' alt='c'>");
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(WebPages.Options(limits: new WebLimits { ImageMemoryBudget = 1_000_000 }), host);
        using (page)
        {
            Task<WebLoadResult> load = page.LoadAsync(path);
            host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            page.Update();
            host.RunUntilIdle();
            page.Update();
            WebImageStore images = page.Images!;
            Assert.Equal(
                [WebImageState.Shown, WebImageState.Shown, WebImageState.NotShown],
                new[] { "a", "b", "c" }.Select(alt => images.StateOf(Item(page, alt)))
            );
            Assert.Equal(960_000, images.HeldBytes);
            Assert.Contains(
                page.Report.Items,
                row => row.Message == "Image s2.jpg is not shown: the page's images need more than the 1,000,000-byte budget."
            );

            // Drawn now without a, which is evicted for c.
            images.Paint([Item(page, "b"), Item(page, "c")]);
            host.RunUntilIdle();
            Assert.Equal(WebImageState.Loading, images.StateOf(Item(page, "a")));
            Assert.Equal(WebImageState.Shown, images.StateOf(Item(page, "c")));
            Assert.Equal(960_000, images.HeldBytes);
        }
    }

    // Two photographs of 400x300 decode in the room of one and a bit: only when the first gives up what a scale made it hold.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_image_held_larger_for_a_scale_leaves_room_for_the_others(bool isShownFirst)
    {
        using var folder = new TempFolder();
        foreach (string name in new[] { "a.jpg", "b.jpg" })
            File.Copy(
                RepositoryFiles.Path("tests/assets/verification/webview/assets/colour/p3-swatches.jpg"),
                Path.Combine(folder.Path, name)
            );
        string path = folder.Write(
            "page.html",
            "<div style='transform:scale(4);transform-origin:0 0'><img src='a.jpg' alt='a' width=50></div><img src='b.jpg' alt='b' width=50>"
        );
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(WebPages.Options(limits: new WebLimits { ImageMemoryBudget = 550_000 }), host);
        page.LoadAsync(path);
        host.RunUntilIdle();
        page.Update();
        host.RunUntilIdle();
        WebImageStore images = page.Images!;
        DisplayList list = page.Frame!;
        if (isShownFirst)
        {
            images.Paint(list.Items.Where(item => item is not ImageItem image || image != Item(page, "b")));
            host.RunUntilIdle();
        }
        for (int i = 0; i < 3; i++)
        {
            images.Paint(list.Items);
            host.RunUntilIdle();
        }
        Assert.Equal(
            [WebImageState.Shown, WebImageState.Shown],
            new[] { "a", "b" }.Select(alt => images.StateOf(Item(page, alt)))
        );
        Assert.DoesNotContain(page.Report.Items, row => row.Kind == PageIssueKind.Limit);
    }

    [Fact]
    public void An_animation_holds_no_more_frames_than_the_budget_has_room_for()
    {
        // spinner.gif is 96x96, four frames of 36,864 bytes; the budget holds three.
        using var folder = new TempFolder();
        File.Copy(
            RepositoryFiles.Path("tests/assets/verification/webview/assets/colour/spinner.gif"),
            Path.Combine(folder.Path, "spinner.gif")
        );
        string path = folder.Write("page.html", "<img src='spinner.gif' alt='a'>");
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(WebPages.Options(limits: new WebLimits { ImageMemoryBudget = 3 * 36_864 }), host);
        using (page)
        {
            Task<WebLoadResult> load = page.LoadAsync(path);
            host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            page.Update();
            host.RunUntilIdle();
            page.Update();
            WebImageStore images = page.Images!;
            Assert.Equal(WebImageState.Shown, images.StateOf(Item(page, "a")));
            Assert.Equal(36_864, images.HeldBytes);
            Assert.Null(images.NextFrameAt);
            Assert.Contains(
                page.Report.Items,
                row =>
                    row.Message
                    == "Animation spinner.gif shows its first frame: its frames need more than the page's image budget has room for."
            );
        }
    }

    [Fact]
    public void An_animation_decoded_again_is_reported_once()
    {
        using var folder = new TempFolder();
        foreach (string name in new[] { "spinner.gif", "p3-swatches.jpg" })
            File.Copy(
                RepositoryFiles.Path("tests/assets/verification/webview/assets/colour/" + name),
                Path.Combine(folder.Path, name)
            );
        string path = folder.Write("page.html", "<img src='spinner.gif' alt='a'><img src='p3-swatches.jpg' alt='b'>");
        var host = new ManualWebHost();
        // Room for the photograph or for one frame of the animation.
        var limits = new WebLimits { ImageMemoryBudget = 500_000, MaxAnimationBytes = 40_000 };
        using WebPage page = WebPage.Create(WebPages.Options(limits: limits), host);
        page.LoadAsync(path);
        host.RunUntilIdle();
        page.Update();
        host.RunUntilIdle();
        WebImageStore images = page.Images!;
        for (int i = 0; i < 3; i++)
            foreach (string alt in new[] { "b", "a" })
            {
                images.Paint([Item(page, alt)]);
                host.RunUntilIdle();
                Assert.Equal(WebImageState.Shown, images.StateOf(Item(page, alt)));
            }
        PageReportItem row = Assert.Single(
            page.Report.Items,
            item => item.Message.StartsWith("Animation spinner.gif", StringComparison.Ordinal)
        );
        Assert.Equal(1, row.Count);
    }

    [Fact]
    public void Images_a_script_replaced_make_room_for_new_ones()
    {
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(WebPages.Options(), host);
        page.LoadHtml("<div></div><script>var n = 0, state;</script>", Path.GetTempPath());
        host.RunUntilIdle();
        for (int i = 0; i < 3; i++)
        {
            page.Dom!.Engine.Evaluate(
                "document.querySelector('div').innerHTML = Array.from({ length: 2000 }, () => `<img src='data:,${n++}'>`).join('')"
            );
            host.RunUntilIdle();
            page.Update();
        }
        page.Dom!.Engine.Evaluate(
            "var i = new Image(); i.onload = () => state = 'load'; i.onerror = () => state = 'error';"
                + "i.src = 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7'"
        );
        host.RunUntilIdle();
        page.Update();
        Assert.Equal("load", page.Dom.Engine.Evaluate("state").Value.ToString());
        Assert.DoesNotContain(page.Report.Items, item => item.Kind == PageIssueKind.Limit);
    }

    [Fact]
    public void Missing_refused_and_undecodable_images_are_broken_and_reported()
    {
        using var folder = new TempFolder();
        folder.Write("bad.png", "not a png");
        string path = folder.Write(
            "page.html",
            "<img src='missing.png' alt='missing'><img src='con.png' alt='device'><img src='bad.png' alt='bad'>"
        );
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            Assert.All(
                ["missing", "device", "bad"],
                alt => Assert.Equal(WebImageState.Broken, page.Images!.StateOf(Item(page, alt)))
            );
            Assert.Equal(
                [
                    (PageIssueKind.File, "Image missing.png not loaded: The file does not exist."),
                    (PageIssueKind.File, "Image con.png not loaded: The device name CON is not read."),
                    (PageIssueKind.File, "Image bad.png could not be decoded: no codec recognises its content."),
                ],
                page.Report.Items.Select(row => (row.Kind, row.Message))
            );
            Assert.Equal("page.html:1:1", page.Report.Items[0].Location);
        }
    }

    // The page's own tile.png is 4 pixels wide and the sheet folder's 8: a url() is relative to the sheet that writes it,
    // through a shorthand, a var() and an import too.
    [Fact]
    public void A_background_image_is_read_from_the_folder_of_the_sheet_that_names_it()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "tile.png"), Png(4, 2));
        Directory.CreateDirectory(Path.Combine(folder.Path, "css"));
        File.WriteAllBytes(Path.Combine(folder.Path, "css", "tile.png"), Png(8, 6));
        folder.Write("css/site.css", "@import url(more.css); #sheet { background: red url(tile.png) }");
        folder.Write("css/more.css", "#import { --p: 3px; background: url(tile.png) var(--p) 0 no-repeat }");
        string path = folder.Write(
            "page.html",
            "<link rel=stylesheet href=css/site.css><style>#own { background-image: url(tile.png) }</style>"
                + "<div id=own>a</div><div id=sheet>b</div><div id=import>c</div><div id=attribute style='background: url(tile.png)'>d</div>"
        );
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        (WebPage page, _) = WebPages.Load(host, path, loader);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            host.RunUntilIdle();
            page.Update();

            Assert.Empty(page.Report.Items);
            Assert.Equal(
                [("own", 4f, 2f), ("sheet", 8f, 6f), ("import", 8f, 6f), ("attribute", 4f, 2f)],
                Images(page).Select(item => (item.Element!.Id!, item.Destination.Width, item.Destination.Height))
            );
            Assert.All(Images(page), item => Assert.Equal(WebImageState.Shown, page.Images!.StateOf(item)));
            Assert.Equal([4, 8, 8, 4], Images(page).Select(item => page.Images!.FrameOf(item)!.Width));
            Assert.Equal(
                2,
                loader
                    .Calls.Select(call => call.Location)
                    .Where(l => l.EndsWith(".png", StringComparison.Ordinal))
                    .Distinct()
                    .Count()
            );
        }
    }

    [Fact]
    public void A_background_image_that_cannot_be_read_is_reported_and_paints_nothing()
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<style>div { background: url(gone.png) } p { background: url(https://example.com/a.png) }</style><div>a</div><p>b</p>"
        );
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            Assert.Empty(Images(page));
            Assert.Equal(2, page.Report.Items.Count);
            Assert.Contains("gone.png", page.Report.Items[0].Message);
            Assert.Contains("network access is off", page.Report.Items[1].Message);
        }
    }

    internal static byte[] Png(int width, int height)
    {
        using var output = new MemoryStream();
        using var pixels = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(pixels)], output, new EncoderOptions());
        return output.ToArray();
    }

    [Fact]
    public void Disposing_the_page_drops_decodes_that_finish_later()
    {
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, ColourPage);
        page.Update();
        Assert.True(host.PendingCount > 0);
        page.Dispose();
        host.RunUntilIdle();
        Assert.Throws<ObjectDisposedException>(() => page.Images);
    }

    // The header read is background work, where an exception that escapes ends the process.
    [Theory]
    [InlineData("photo.png")]
    [InlineData("icon.svg")]
    public void Closing_the_page_while_a_header_is_read_ends_the_read_quietly(string image)
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "photo.png"), PngHeader(8, 8));
        string shapes = string.Concat(Enumerable.Repeat("<rect width='1' height='1'/>", 3_000));
        folder.Write("icon.svg", $"<svg xmlns='http://www.w3.org/2000/svg' width='8' height='8'>{shapes}</svg>");
        string path = folder.Write("page.html", $"<img src='{image}'>");
        var host = new ManualWebHost();
        WebPage? page = null;
        var loader = new CallbackLoader(location =>
        {
            if (location.EndsWith(image, StringComparison.Ordinal))
                page!.Dispose();
        });
        page = WebPage.Create(WebPages.Options(loader), host);

        Task<WebLoadResult> load = page.LoadAsync(path);
        host.RunUntilIdle();

        Assert.True(load.IsCompleted);
    }

    [Fact]
    public void An_animation_with_the_largest_play_count_and_delay_plays()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(Path.Combine(folder.Path, "a.png"), Apng(plays: int.MaxValue, delaySeconds: ushort.MaxValue));
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, folder.Write("page.html", "<img src='a.png' alt='a'>"));
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();

            Assert.Equal(WebImageState.Shown, page.Images!.StateOf(Item(page, "a")));
            Assert.Equal(TimeSpan.FromSeconds(ushort.MaxValue), page.Images.NextFrameAt);
        }
    }

    // The spinner's frame: 0 lights the top red, 1 the right and bottom amber, 2 the left green, 3 nothing.
    private static int Spoke(WebImageFrame frame)
    {
        if (Pixel(frame, 48, 10).R > 210)
            return 0;
        if (Pixel(frame, 86, 48).R > 230)
            return 1;
        if (Pixel(frame, 10, 48) is { G: > 160, R: < 100 })
            return 2;
        return 3;
    }

    private static WebImageFrame Decoded(string pagePath, string alt)
    {
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, pagePath);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            page.Update();
            WebImageFrame frame = page.Images!.FrameOf(Item(page, alt))!;
            // The frame's pixels outlive the page only as a copy.
            return new WebImageFrame(frame.Width, frame.Height, frame.Stride, frame.Pixels.ToArray(), frame.Version);
        }
    }

    private static (byte R, byte G, byte B, byte A) Pixel(WebImageFrame frame, int x, int y)
    {
        ReadOnlySpan<byte> pixel = frame.Pixels.Span.Slice(y * frame.Stride + x * 4, 4);
        return (pixel[2], pixel[1], pixel[0], pixel[3]);
    }

    private static IEnumerable<ImageItem> Images(WebPage page) => page.Frame!.Items.OfType<ImageItem>();

    private static ImageItem Item(WebPage page, string alt) =>
        Images(page).Single(item => item.Element?.GetAttributeValue("alt") == alt);

    private static LayoutRect Size(WebPage page, string alt)
    {
        HtmlElement element = Item(page, alt).Element!;
        LayoutRect box = page.Layout!.BorderBox(element)!.Value;
        return new LayoutRect(0, 0, box.Width, box.Height);
    }

    // A PNG of a size whose pixels are never read: a header, one empty data chunk and the end.
    private static byte[] PngHeader(int width, int height)
    {
        var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;
        Chunk(stream, "IHDR", header);
        var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write([0, 0, 0, 0]);
        Chunk(stream, "IDAT", data.ToArray());
        Chunk(stream, "IEND", []);
        return stream.ToArray();
    }

    // Two 1x1 grey frames.
    private static byte[] Apng(int plays, ushort delaySeconds)
    {
        var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(stream, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 0, 0, 0, 0]);
        byte[] control = [0, 0, 0, 2, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(control.AsSpan(4), plays);
        Chunk(stream, "acTL", control);
        for (byte frame = 0; frame < 2; frame++)
        {
            byte[] header = new byte[26];
            header[3] = frame;
            header[7] = header[11] = 1;
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(20), delaySeconds);
            header[23] = 1;
            Chunk(stream, "fcTL", header);
            var data = new MemoryStream();
            using (var zlib = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
                zlib.Write([0, (byte)(frame * 255)]);
            Chunk(stream, frame == 0 ? "IDAT" : "fdAT", frame == 0 ? data.ToArray() : [0, 0, 0, 2, .. data.ToArray()]);
        }
        Chunk(stream, "IEND", []);
        return stream.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        stream.Write(length);
        byte[] typed = [.. type.Select(c => (byte)c), .. data];
        stream.Write(typed);
        BinaryPrimitives.WriteUInt32BigEndian(length, Crc32(typed));
        stream.Write(length);
    }

    private static uint Crc32(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    // A manual host that marks the background work it runs.
    private sealed class BackgroundFlagHost : IWebHost
    {
        private readonly ManualWebHost _inner = new();

        internal bool InBackground { get; private set; }

        public TimeSpan Now => _inner.Now;

        public void Post(Action callback) => _inner.Post(callback);

        public bool SetClipboardText(string text) => false;

        public void ShowAlert(string message) { }

        public void RunBackground(Action work) =>
            _inner.RunBackground(() =>
            {
                InBackground = true;
                try
                {
                    work();
                }
                finally
                {
                    InBackground = false;
                }
            });

        internal void RunUntilIdle() => _inner.RunUntilIdle();
    }

    private sealed class CallbackLoader(Action<string> loaded) : IResourceLoader
    {
        public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
        {
            ResourceLoadResult result = LocalResourceLoader.Instance.Load(location, maxBytes, cancellationToken);
            loaded(location);
            return result;
        }
    }

    private sealed class FlagLoader(BackgroundFlagHost host) : IResourceLoader
    {
        internal List<(string Location, bool InBackground)> Reads { get; } = [];

        public ResourceLoadResult Load(string location, int maxBytes, CancellationToken cancellationToken)
        {
            Reads.Add((location, host.InBackground));
            return LocalResourceLoader.Instance.Load(location, maxBytes, cancellationToken);
        }
    }
}
