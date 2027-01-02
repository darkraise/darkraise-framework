using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Tests.Web.Fonts;
using Darkraise.Tests.Web.Images;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Limits;

// What a page and its frames hold together, and who gives way: each picture here is one of 500 by 500 pixels, a million bytes.
[Trait("Category", "Webview")]
public sealed class PageMemoryTests
{
    private const int MiB = 1024 * 1024;

    private readonly FakeNetwork _network = new();

    private NetworkPage Open(string body, long memory, int pictures = 0, ScriptLimits? scripts = null)
    {
        byte[] png = WebImageStoreTests.Png(500, 500);
        for (int i = 0; i < pictures; i++)
            _network.Give($"https://site.test/{i}.png", "image/png", png);
        _network.Html(FrameSites.Top, $"<!doctype html><body style='margin:0'><script></script>{body}");
        NetworkPage page = _network.Page(
            limits: new WebLimits { MemoryBudget = memory, Scripts = scripts ?? ScriptLimits.Default }
        );
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        return page;
    }

    private static string Pictures(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"<img id=i{i} src={i}.png width=500 height=500>"));

    private static WebImageState[] States(NetworkPage page) =>
        [.. page.View.Frame!.Items.OfType<ImageItem>().Select(page.View.Images!.StateOf)];

    private static int Shown(NetworkPage page) => States(page).Count(state => state == WebImageState.Shown);

    private static IEnumerable<string> Limits(NetworkPage page) =>
        page.Issues.Where(issue => issue.Kind == PageIssueKind.Limit).Select(issue => issue.Message);

    // Strings that share nothing, of 200,000 bytes each.
    private static string Hold(int megabytes) =>
        $"held = []; for (let i = 0; i < {megabytes * 5}; i++) held.push('x'.repeat(99990) + i);";

    // Enough for the heap to be measured again.
    private const string Measure = "for (let i = 0; i < 60; i++) 'y'.repeat(99990) + i;";

    private static readonly ScriptLimits Scripts = new() { MaxLiveBytes = 32 * MiB };

    [Fact]
    public void The_limit_is_a_gibibyte_and_no_less_than_a_byte()
    {
        Assert.Equal(1_073_741_824, WebLimits.Default.MemoryBudget);
        Assert.Throws<ArgumentOutOfRangeException>(() => new WebLimits { MemoryBudget = 0 });
    }

    [Fact]
    public void A_picture_past_the_memory_is_left_out_and_not_read_in_each_frame()
    {
        using NetworkPage page = Open(Pictures(3), 2_600_000, pictures: 3);

        Assert.Equal([WebImageState.Shown, WebImageState.Shown, WebImageState.NotShown], States(page));
        int requests = _network.Requests.Count;
        for (int i = 0; i < 20; i++)
        {
            page.Repaint();
            Assert.Equal(0, page.View.Images!.DecodesInFlight);
            page.Rest();
        }

        Assert.Equal(requests, _network.Requests.Count);
        Assert.InRange(page.View.Memory!.Held, 2_000_000, 2_600_000);
        Assert.Equal(
            ["Image https://site.test/2.png is not shown: the page needs its 2,600,000 bytes of memory for the rest."],
            Limits(page)
        );
    }

    [Fact]
    public void A_source_that_there_is_no_room_for_takes_none_of_a_drawn_picture()
    {
        using NetworkPage page = Open(Pictures(2), 2_600_000, pictures: 2);

        for (int i = 0; i < 3; i++)
        {
            page.Run($"document.body.prepend(Object.assign(new Image(), {{ alt: 'a', src: '{i}x.png?' + 'y'.repeat(200000) }}))");
            page.View.Update();
            Assert.Equal(2, Shown(page));
            page.Rest();
        }

        Assert.Equal(
            ["An image in an address is not shown: the page needs its 2,600,000 bytes of memory for the rest."],
            Limits(page)
        );
    }

    // As one of too many pixels it is there and empty, and it is read once there is room.
    [Fact]
    public void A_picture_in_an_address_waits_for_room_and_is_not_broken()
    {
        string picture = "data:image/png," + string.Concat(WebImageStoreTests.Png(500, 500).Select(b => $"%{b:X2}"));
        picture += new string('0', 100_000);
        using NetworkPage page = Open(Pictures(2), 2_200_000, pictures: 2);

        page.Run($"s = []; n = new Image(); n.onload = n.onerror = e => s.push(e.type); n.src = '{picture}'");
        page.Rest();
        Assert.Equal("load 0", page.Eval("s.join() + ' ' + n.naturalWidth"));
        page.Run("document.body.append(n)");
        page.Rest();
        Assert.Equal([WebImageState.Shown, WebImageState.Shown], States(page)[..2]);
        Assert.Single(Limits(page));

        page.Run("i0.remove(); i1.remove()");
        page.Rest();
        Assert.Equal("500", page.Eval("n.naturalWidth"));
        Assert.Equal([WebImageState.Shown], States(page));
        Assert.Empty(Limits(page));
    }

    [Fact]
    public void A_short_address_is_asked_for_also_while_the_page_holds_too_much()
    {
        using NetworkPage page = Open(Pictures(2), 2_600_000, pictures: 2);
        PageMemory memory = page.View.Memory!;
        memory.ChangePictures(1_000_000);

        page.Run("s = []; n = new Image(); n.onload = n.onerror = e => s.push(e.type); n.src = '0.png?again'");
        _network.Give("https://site.test/0.png?again", "image/png", WebImageStoreTests.Png(500, 500));
        page.Rest();

        Assert.Equal("load 500", page.Eval("s.join() + ' ' + n.naturalWidth"));
    }

    [Fact]
    public void A_picture_that_is_not_drawn_gives_its_room_to_one_that_is()
    {
        using NetworkPage page = Open(Pictures(3), 2_600_000, pictures: 3);

        page.Run("i0.style.display = 'none'");
        page.Rest();

        Assert.Equal([WebImageState.Shown, WebImageState.Shown], States(page));
        Assert.Empty(Limits(page));
    }

    [Fact]
    public void Files_that_are_kept_count_and_go_before_pixels()
    {
        byte[] noise = new byte[900_000];
        new Random(7).NextBytes(noise);
        _network.Give("https://site.test/0.png", "image/png", [.. WebImageStoreTests.Png(500, 500), .. noise]);
        _network.Html(FrameSites.Top, "<!doctype html><script></script><img src=0.png>");
        using NetworkPage page = _network.Page(limits: new WebLimits { MemoryBudget = 2_500_000 });
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        Assert.InRange(page.View.Memory!.Held, 1_900_000, 2_500_000);

        _network.Give("https://site.test/1.png", "image/png", WebImageStoreTests.Png(500, 500));
        page.Run("document.body.append(Object.assign(new Image(), { src: '1.png' }))");
        page.Rest();

        Assert.Equal([WebImageState.Shown, WebImageState.Shown], States(page));
        Assert.InRange(page.View.Memory!.Held, 2_000_000, 2_500_000);
    }

    [Fact]
    public void Scripts_get_the_room_of_the_pictures_which_come_back_when_they_need_it_no_more()
    {
        using NetworkPage page = Open(Pictures(10), 16 * MiB, pictures: 10, Scripts);
        Assert.Equal(10, Shown(page));

        page.Run(Hold(11) + Measure);
        page.Rest();

        Assert.InRange(Shown(page), 1, 5);
        Assert.InRange(page.View.Memory!.Held, 11_000_000, 16 * MiB);
        Assert.Equal("3", page.Eval("1 + 2"));

        page.Run("held = null;" + Measure);
        page.Rest();

        Assert.Equal(10, Shown(page));
        Assert.Empty(Limits(page));
    }

    [Fact]
    public void A_picture_that_goes_time_and_again_waits_longer_and_comes_back()
    {
        using NetworkPage page = Open(Pictures(10), 16 * MiB, pictures: 10, Scripts);

        for (int i = 0; i < 5; i++)
        {
            page.Run(Hold(11) + Measure);
            page.Rest();
            Assert.InRange(Shown(page), 1, 5);
            page.Run("held = null;" + Measure);
            page.Rest();
            Assert.Equal(i == 0, Shown(page) == 10);
        }

        Assert.NotNull(page.View.NextWake);
        page.Advance(1000);
        page.Rest();
        Assert.Equal(10, Shown(page));
        Assert.Empty(Limits(page));
    }

    // Four of them wait for larger pixels when the page needs its room, and show the smaller ones they have.
    [Fact]
    public void A_picture_that_had_to_go_while_it_waited_is_not_reported_once_it_is_back()
    {
        using NetworkPage page = Open(
            string.Concat(Enumerable.Range(0, 6).Select(i => $"<img src={i}.png width=250 height=250>")),
            16 * MiB,
            pictures: 6,
            Scripts
        );
        page.Run("document.querySelectorAll('img').forEach(i => i.width = i.height = 500)");
        page.View.Update();
        Assert.Equal(2, page.View.Images!.DecodesInFlight);

        page.Run(Hold(13) + Measure);
        Assert.NotEmpty(Limits(page));
        page.Run("held = null;" + Measure);
        page.Rest();

        Assert.Equal(6, Shown(page));
        Assert.Empty(Limits(page));
    }

    [Fact]
    public void Files_that_are_kept_make_no_decode_late()
    {
        byte[] noise = new byte[900_000];
        new Random(7).NextBytes(noise);
        _network.Give("https://site.test/noise.png", "image/png", [.. WebImageStoreTests.Png(500, 500), .. noise]);
        using NetworkPage page = Open("<img src=noise.png><img id=i style='display:none' src=0.png>", 3_200_000, pictures: 1);
        page.Run("i.style.display = ''");
        page.View.Update();
        Assert.Equal(1, page.View.Images!.DecodesInFlight);

        PageMemory memory = page.View.Memory!;
        memory.ChangePictures(memory.Left + 500_000);
        page.Host.RunUntilIdle();

        Assert.Equal([WebImageState.Shown, WebImageState.Shown], States(page));
        Assert.Empty(Limits(page));
    }

    // Neither the files that are kept nor the pixels beyond the size that is drawn are enough for it alone.
    [Fact]
    public void A_picture_takes_the_room_of_files_and_of_larger_pixels_together()
    {
        byte[] noise = new byte[800_000];
        new Random(7).NextBytes(noise);
        for (int i = 0; i < 2; i++)
            _network.Give($"https://site.test/n{i}.png", "image/png", [.. WebImageStoreTests.Png(500, 500), .. noise]);
        _network.Give("https://site.test/big.png", "image/png", WebImageStoreTests.Png(770, 770));
        using NetworkPage page = Open("<img id=a src=n0.png><img id=b src=n1.png>", 3_850_000);
        Assert.InRange(page.View.Memory!.Held, 3_600_000, 3_700_000);

        page.Run("a.width = b.width = 250; document.body.append(Object.assign(new Image(), { src: 'big.png' }))");
        page.Rest();

        Assert.Equal([WebImageState.Shown, WebImageState.Shown, WebImageState.Shown], States(page));
        Assert.Empty(Limits(page));
    }

    [Fact]
    public void Scripts_that_need_all_of_it_on_their_own_are_stopped()
    {
        using NetworkPage page = Open(Pictures(4), 10 * MiB, pictures: 4, Scripts);

        ScriptError? error = page.View.Dom!.Engine.Evaluate(Hold(20)).Error;
        page.Rest();

        Assert.Equal("The scripts need more memory than the page has left", error!.Message);
        Assert.NotNull(page.View.Dom!.Engine.StoppedBy);
        Assert.NotNull(page.View.Frame);
    }

    [Fact]
    public void Scripts_get_the_room_of_a_font_that_no_text_uses_any_more()
    {
        byte[] font = [.. TestFont.Of("abc ", 300).Bytes(), .. new byte[3_000_000]];
        _network.Give("https://site.test/a.ttf", "font/ttf", font);
        using NetworkPage page = Open(
            "<style>@font-face { font-family: X; src: url(a.ttf) } p { font-family: X }</style><p>a</p>",
            10 * MiB,
            scripts: Scripts
        );
        Assert.InRange(page.View.Memory!.Held, 3_000_000, 4_000_000);
        page.Run("document.styleSheets[0].deleteRule(0)");
        page.Rest();

        page.Run(Hold(8) + Measure);

        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        Assert.InRange(page.View.Memory!.Held, 8_000_000, 10 * MiB);
    }

    [Fact]
    public void A_layout_past_the_memory_is_cut_and_the_page_goes_on()
    {
        using NetworkPage page = Open(string.Concat(Enumerable.Repeat("<p>text</p>", 3000)), 4 * MiB);

        Assert.Equal(["The page has more boxes and text than are laid out at once: the rest is not shown."], Limits(page));
        Assert.InRange(page.View.Memory!.Held, 1, 4 * MiB);
        Assert.NotEmpty(page.View.Frame!.Items.OfType<TextRunItem>());
        page.Run("document.querySelectorAll('p').forEach((p, i) => i > 20 && p.remove())");
        page.Rest();
        Assert.Empty(Limits(page));
    }

    [Fact]
    public void A_layout_gives_way_before_the_scripts_are_stopped()
    {
        using NetworkPage page = Open(string.Concat(Enumerable.Repeat("<p>text</p>", 5000)), 24 * MiB, scripts: Scripts);
        Assert.Empty(Limits(page));

        page.Run(Hold(18) + Measure);
        page.Rest();

        Assert.Equal(["The page has more boxes and text than are laid out at once: the rest is not shown."], Limits(page));
        Assert.Equal("3", page.Eval("1 + 2"));
        Assert.InRange(page.View.Memory!.Held, 18_000_000, 24 * MiB);

        page.Run("held = null;" + Measure);
        page.Rest();
        Assert.Empty(Limits(page));
        Assert.Equal("5000", page.Eval("[...document.querySelectorAll('p')].filter(p => p.offsetHeight > 0).length"));
    }

    [Fact]
    public void A_frame_that_was_cut_is_whole_once_another_one_is_gone()
    {
        const string Second = "https://site.test/second.html";
        _network.Html(FrameSites.Own, "<!doctype html><script></script>" + string.Concat(Enumerable.Repeat("<p>text</p>", 3000)));
        _network.Html(Second, string.Concat(Enumerable.Repeat("<p>text</p>", 3000)));
        using NetworkPage page = Open("<iframe id=a src=frame.html></iframe><iframe id=b src=second.html></iframe>", 10 * MiB);
        Assert.NotEmpty(Limits(page));

        page.Run("a.remove()");
        page.Rest();

        Assert.Empty(Limits(page));
    }

    [Fact]
    public void The_lists_a_page_is_searched_in_count_while_they_are_kept()
    {
        using NetworkPage page = Open(string.Concat(Enumerable.Repeat("<p>text</p>", 500)), 64 * MiB);
        page.Repaint();
        long before = page.View.Memory!.Held;

        page.View.HitTest(10, 9_000);
        Assert.InRange(page.View.Memory!.Held, before + 10_000, 64 * MiB);
        page.Repaint();

        Assert.Equal(before, page.View.Memory!.Held);
    }

    [Fact]
    public void The_markup_of_a_drawing_counts_until_it_is_gone()
    {
        string svg =
            $"<svg xmlns='http://www.w3.org/2000/svg' width='9' height='9'><path d='M0 0{string.Concat(Enumerable.Repeat("L1 1", 50_000))}'/></svg>";
        _network.Give("https://site.test/a.svg", "image/svg+xml", svg);
        using NetworkPage page = Open("", 8 * MiB);
        page.Repaint();
        PageMemory memory = page.View.Memory!;
        long before = memory.Held;

        page.Run("document.body.append(Object.assign(new Image(), { id: 'i', src: 'a.svg' }))");
        page.Rest();
        // The file that is kept and the markup made of it.
        Assert.InRange(memory.Held, before + 400_000, before + 500_000);
        page.Dispose();
        Assert.Equal(0, memory.Held);
    }

    [Fact]
    public void A_frame_counts_with_the_page_around_it_until_it_is_gone()
    {
        _network.Html(FrameSites.Own, "<!doctype html><script></script><p>Framed</p>" + Pictures(2));
        using NetworkPage page = Open("<div id=d></div>", 4 * MiB, pictures: 2);
        page.Repaint();
        PageMemory memory = page.View.Memory!;
        long before = memory.Held;

        for (int i = 0; i < 3; i++)
        {
            page.Run("d.innerHTML = '<iframe width=600 height=1200 src=frame.html></iframe>'");
            page.Rest();
            Assert.Same(memory, page.Frame().Memory);
            Assert.InRange(memory.Held, before + 2_000_000, 4 * MiB);
            page.Run("d.innerHTML = ''");
            page.Rest();
        }

        Assert.Equal(before, memory.Held);
    }

    [Fact]
    public void Frames_that_hold_too_much_lose_their_own_scripts_and_not_those_of_the_window()
    {
        _network.Html(FrameSites.Own, "<!doctype html><script></script>");
        using NetworkPage page = Open("<iframe src=frame.html></iframe>", 20 * MiB, scripts: Scripts);

        ScriptEngine frame = page.Frame().Dom!.Engine;
        ScriptError? error = frame.Evaluate(Hold(8)).Error;
        page.Run(Hold(10) + Measure);
        page.Rest();

        Assert.Equal("The scripts need more memory than the page has left", error!.Message);
        Assert.NotNull(frame.StoppedBy);
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        Assert.Equal("50", page.Eval("held.length"));
    }

    // None of them is closed before the window's scripts are measured.
    [Fact]
    public void Many_frames_that_are_stopped_at_once_take_nothing_from_the_window()
    {
        _network.Html(FrameSites.Own, "<!doctype html><script></script>");
        using NetworkPage page = Open(
            string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 6)),
            20 * MiB,
            scripts: Scripts
        );
        long before = page.View.Memory!.Held;

        ScriptEngine[] frames = [.. page.View.FramePages.Select(frame => frame.Dom!.Engine)];
        foreach (ScriptEngine frame in frames)
            frame.Evaluate("held = 'x'.repeat(3000000) + 1;" + Measure);
        page.View.Dom!.Engine.Evaluate(Hold(9) + Measure);

        Assert.All(frames, frame => Assert.NotNull(frame.StoppedBy));
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        page.Run("held = null;" + Measure);
        page.Rest();
        Assert.InRange(page.View.Memory!.Held, 0, before + 2 * MiB);
    }

    [Fact]
    public void A_style_sheet_that_does_not_fit_is_left_out()
    {
        _network.Give("https://site.test/a.css", "text/css", "p { color: red }" + new string(' ', 3 * MiB));
        _network.Give("https://site.test/b.css", "text/css", "p { width: 50px }");
        using NetworkPage page = Open("<link rel=stylesheet href=a.css><link rel=stylesheet href=b.css><p id=p>a</p>", 4 * MiB);

        Assert.Equal("rgb(0, 0, 0) 50px", page.Eval("getComputedStyle(p).color + ' ' + getComputedStyle(p).width"));
        Assert.InRange(page.View.Memory!.Held, 1, MiB);
        Assert.Equal(["The page names more style sheets than it can read: the rest are left out."], Limits(page));
    }

    [Fact]
    public void Many_frames_share_what_there_is()
    {
        _network.Html(FrameSites.Own, string.Concat(Enumerable.Repeat("<p>text</p>", 2000)));
        using NetworkPage page = Open(
            "<p>Window</p>" + string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 8)),
            6 * MiB
        );

        Assert.InRange(page.View.Memory!.Held, 1, 6 * MiB);
        Assert.Contains(page.View.Frame!.Items.OfType<TextRunItem>(), run => run.Text == "Window");
        Assert.Contains(Limits(page), message => message.Contains("more boxes and text", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_that_is_closed_holds_nothing()
    {
        _network.Html(FrameSites.Own, "<!doctype html><script>held = 'x'.repeat(100000)</script>" + Pictures(2));
        NetworkPage page = Open(
            "<style>p { color: red }</style><p>text</p><iframe src=frame.html></iframe>" + Pictures(3),
            64 * MiB,
            pictures: 3,
            Scripts
        );
        page.Run(Hold(5));
        PageMemory memory = page.View.Memory!;
        Assert.InRange(memory.Held, 6_000_000, 64 * MiB);

        // One picture is still decoded.
        page.Run("document.body.append(Object.assign(new Image(), { src: '2.png', width: 200 }))");
        page.View.Update();
        page.Dispose();
        page.Host.RunUntilIdle();

        Assert.Equal(0, memory.Held);
    }

    [Fact]
    public void What_goes_soon_after_it_came_back_waits_longer_each_time()
    {
        TimeSpan now = TimeSpan.Zero;
        var memory = new PageMemory(6400, () => now);
        memory.ChangePictures(5400);
        Assert.Equal(900, memory.RoomToReturn);

        double[] waits = new double[8];
        for (int i = 0; i < waits.Length; i++)
        {
            memory.Gone();
            memory.Gone();
            waits[i] = (memory.ReturnsAt - now).TotalSeconds;
            now = memory.ReturnsAt;
            Assert.True(memory.MayReturn);
            memory.Returned();
        }
        Assert.Equal([0, 1, 2, 4, 8, 16, 32, 32], waits);

        now += TimeSpan.FromMinutes(1);
        memory.Gone();
        Assert.Equal(now, memory.ReturnsAt);
    }

    [Fact]
    public void Counts_of_pictures_from_several_threads_add_up()
    {
        var memory = new PageMemory(1000, () => TimeSpan.Zero);
        Parallel.For(
            0,
            20_000,
            i =>
            {
                memory.ChangePictures(i);
                memory.ChangePictures(-i);
            }
        );
        Assert.Equal(0, memory.Held);
    }
}
