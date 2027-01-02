using Darkraise.Layout.Painting;
using Darkraise.Scripting;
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

        Assert.Contains("The page names more images than it can show: the rest are left out.", Limits(page));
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
        page.Repaint();
        page.Rest();

        Assert.Equal(10, Shown(page));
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
        using NetworkPage page = Open(string.Concat(Enumerable.Repeat("<p>text</p>", 5000)), 18 * MiB, scripts: Scripts);
        Assert.Empty(Limits(page));

        page.Run(Hold(12) + Measure);
        page.Rest();

        Assert.Equal(["The page has more boxes and text than are laid out at once: the rest is not shown."], Limits(page));
        Assert.Equal("3", page.Eval("1 + 2"));
        Assert.InRange(page.View.Memory!.Held, 12_000_000, 18 * MiB);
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

    // What holds a little more in one frame and a little less in the next pushes a picture out a few times at most.
    [Fact]
    public void A_picture_that_had_to_go_waits_for_more_room_each_time()
    {
        var memory = new PageMemory(6400);
        memory.ChangePictures(5400);

        Assert.True(memory.CouldMakeRoom(1000));
        Assert.False(memory.CouldTakeBack(1000, 0));
        Assert.True(memory.CouldTakeBack(900, 0));
        Assert.False(memory.CouldTakeBack(900, 1));
        Assert.True(memory.CouldTakeBack(800, 1));
        memory.ChangePictures(-5400);
        Assert.True(memory.CouldTakeBack(3200, 1000));
        Assert.False(memory.CouldTakeBack(3201, 1000));
    }

    [Fact]
    public void Counts_of_pictures_from_several_threads_add_up()
    {
        var memory = new PageMemory(1000);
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
