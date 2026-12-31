using Darkraise.Layout.Painting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebPageFrameInputTests
{
    private const string Fields =
        "<input id=a style='position:absolute;left:0;top:0;width:100px;height:20px'><input id=b style='position:absolute;left:0;top:40px;width:100px;height:20px'>";

    private readonly FakeNetwork _network = new();

    private static bool Key(NetworkPage page, string key, WebModifiers modifiers = WebModifiers.None)
    {
        bool used = WebInteraction.Key(page.View, key, modifiers);
        page.Rest();
        return used;
    }

    [Fact]
    public void The_pointer_reaches_a_frame_in_its_own_coordinates()
    {
        using NetworkPage page = _network.OpenFrame(
            "<script>for (const t of ['mousedown', 'mouseup', 'click']) addEventListener(t, e => console.log(t, e.clientX, e.clientY))</script>"
        );
        page.Run("for (const t of ['mousedown', 'click']) addEventListener(t, e => console.log('page', t))");

        page.ClickIn(30, 40);

        Assert.Equal(["mousedown 30 40", "mouseup 30 40", "click 30 40"], page.Log);
    }

    [Fact]
    public void A_transform_moves_the_pointer_with_the_frame()
    {
        _network.Html(FrameSites.Own, "<script>addEventListener('click', e => console.log(e.clientX, e.clientY))</script>");
        using NetworkPage page = _network.OpenTop(
            $"<iframe src=frame.html style='{FrameSites.Placed};transform-origin:0 0;transform:scale(2)'></iframe>"
        );

        page.ClickIn(60, 80);

        Assert.Equal(["30 40"], page.Log);
    }

    [Fact]
    public void A_press_in_a_frame_keeps_the_pointer_there_until_it_ends()
    {
        using NetworkPage page = _network.OpenFrame(
            "<script>for (const t of ['mousemove', 'mouseup']) addEventListener(t, e => console.log(t, e.clientX))</script>"
        );
        page.Run("addEventListener('mousemove', () => console.log('page'))");

        WebInteraction.Down(page.View, (110, 60));
        WebInteraction.Move(page.View, (700, 60), WebPointerButton.Primary);
        WebInteraction.Up(page.View, (700, 60));
        page.Rest();
        Assert.Equal(["mousemove 600", "mouseup 600"], page.Log.Where(line => !line.EndsWith(" 10", StringComparison.Ordinal)));

        page.Log.Clear();
        WebInteraction.Move(page.View, (701, 60));
        page.Rest();
        Assert.Equal(["page"], page.Log);
    }

    [Fact]
    public void A_press_in_the_page_stays_with_the_page()
    {
        using NetworkPage page = _network.OpenFrame("<script>addEventListener('mousemove', () => console.log('frame'))</script>");
        page.Run("addEventListener('mousemove', e => console.log('page', e.clientX))");

        WebInteraction.Down(page.View, (700, 60));
        WebInteraction.Move(page.View, (150, 60), WebPointerButton.Primary);
        WebInteraction.Up(page.View, (150, 60));

        Assert.Contains("page 150", page.Log);
        Assert.DoesNotContain("frame", page.Log);
    }

    [Fact]
    public void A_box_over_a_frame_takes_the_pointer()
    {
        using NetworkPage page = _network.OpenFrame("<script>addEventListener('click', () => console.log('frame'))</script>");
        page.Run(
            "document.body.insertAdjacentHTML('beforeend', '<div onclick=\"console.log(1)\" style=\"position:absolute;left:100px;top:50px;width:50px;height:50px\"></div>')"
        );
        page.Rest();

        page.ClickIn();

        Assert.Equal(["1"], page.Log);
    }

    [Fact]
    public void The_cursor_title_and_link_are_the_frames()
    {
        using NetworkPage page = _network.OpenFrame(
            "<a href=x.html title=Tip style='position:absolute;inset:0;cursor:pointer'>A</a>"
        );

        WebInteraction.Move(page.View, (120, 70));
        Assert.Equal(
            ("pointer", "Tip", "https://other.test/x.html"),
            (page.View.Cursor, page.View.HoveredTitle, page.View.HoveredLink)
        );

        WebInteraction.Move(page.View, (700, 500));
        Assert.Equal((null, null), (page.View.HoveredTitle, page.View.HoveredLink));
    }

    [Fact]
    public void The_wheel_scrolls_the_frame_and_at_its_end_the_page()
    {
        using NetworkPage page = _network.OpenFrame("<div style='height:300px'></div>");
        page.Run("document.body.insertAdjacentHTML('beforeend', '<div style=\"height:3000px\"></div>')");
        page.Rest();

        WebInteraction.Wheel(page.View, (150, 100), 500);
        page.Rest();
        Assert.Equal("100 0", page.Frame().Eval("scrollY") + " " + page.Eval("scrollY"));
        PushScrollItem scroll = page.Repaint().Items.OfType<PushScrollItem>().First(item => item.Element!.Id == "f");
        Assert.Equal((100f, 300f), (scroll.ScrollY, scroll.ScrollHeight));

        WebInteraction.Wheel(page.View, (150, 100), 40);
        page.Rest();
        Assert.Equal("100 40", page.Frame().Eval("scrollY") + " " + page.Eval("scrollY"));
    }

    [Fact]
    public void Keys_and_text_go_to_the_field_in_the_frame()
    {
        using NetworkPage page = _network.OpenFrame(Fields);
        page.ClickIn();

        page.View.DispatchTextInput("ab");
        Key(page, "Backspace");

        Assert.Equal("a", page.Frame().Eval("a.value"));
        Assert.Equal("a", page.View.FocusedField!.Value);
        page.View.SetFieldValue(page.View.FocusedField, "set");
        page.Rest();
        Assert.Equal("set", page.Frame().Eval("a.value"));
    }

    [Fact]
    public void Tab_goes_through_a_frame_both_ways()
    {
        using NetworkPage page = _network.OpenFrame(Fields);
        page.Run(
            "f.insertAdjacentHTML('beforebegin', '<input id=x>'); f.insertAdjacentHTML('afterend', '<input id=y>'); x.focus()"
        );
        page.Rest();
        var way = new List<string>();
        for (int i = 0; i < 3; i++)
            Step(WebModifiers.None);
        for (int i = 0; i < 3; i++)
            Step(WebModifiers.Shift);

        Assert.Equal(["f a", "f b", "y ", "f b", "f a", "x "], way);

        void Step(WebModifiers modifiers)
        {
            Assert.True(Key(page, "Tab", modifiers));
            way.Add(page.Eval("document.activeElement.id") + " " + page.Frame().Eval("document.activeElement.id"));
        }
    }

    [Fact]
    public void A_script_of_another_site_does_not_take_the_keys()
    {
        using NetworkPage page = _network.OpenFrame(Fields + "<script>onmessage = () => a.focus()</script>");
        page.Run("f.insertAdjacentHTML('beforebegin', '<input id=x>'); x.focus(); f.contentWindow.postMessage(1, '*')");
        page.Rest();

        page.View.DispatchTextInput("k");

        Assert.Equal("k", page.Eval("x.value"));
        Assert.Equal("", page.Frame().Eval("a.value"));
    }

    [Fact]
    public void A_page_gives_a_frame_the_focus()
    {
        using NetworkPage page = _network.OpenFrame(Fields);

        page.Run("f.contentWindow.focus()");

        Assert.Equal("f", page.Eval("document.activeElement.id"));
    }

    [Fact]
    public void Selected_text_of_a_frame_is_copied()
    {
        using NetworkPage page = _network.OpenFrame("<p style='margin:0'>Some words</p>");
        WebInteraction.Click(page.View, (102, 55));

        Key(page, "a", WebModifiers.Control);
        Assert.Equal("Some words", page.View.SelectedText.Trim());
    }

    [Fact]
    public void The_menu_asked_for_in_a_frame_is_the_windows()
    {
        using NetworkPage page = _network.OpenFrame("<a href=x.html style='position:absolute;inset:0'>A</a>");
        WebContextMenuEventArgs? asked = null;
        page.View.ContextMenuRequested += (_, e) => asked = e;

        WebInteraction.Click(page.View, (130, 90), button: WebPointerButton.Secondary);
        page.Rest();

        Assert.Equal("https://other.test/x.html", asked!.Link);
    }

    [Fact]
    public void The_editor_lies_over_the_field_of_a_frame()
    {
        _network
            .Html(FrameSites.Own, "<!doctype html><script></script>" + Fields)
            .Html(
                FrameSites.Top,
                $"<!doctype html><script></script><iframe id=f src=frame.html style='{FrameSites.Placed}'></iframe><div style='height:3000px'></div>"
            );
        var editor = new RecordingEditor();
        using NetworkPage page = _network.Page(editor: editor);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();

        page.ClickIn();
        DisplayRect bounds = editor.Placement!.Bounds;
        Assert.InRange(bounds.X, 100, 105);
        Assert.InRange(bounds.Y, 50, 55);
        Assert.False(editor.Placement.IsHidden);

        page.View.ScrollTo(null, 0, 30);
        page.Rest();
        Assert.Equal(bounds.Y - 30, editor.Placement!.Bounds.Y);

        page.View.ScrollTo(null, 0, 1000);
        page.Rest();
        Assert.True(editor.Placement!.IsHidden);

        page.View.ScrollTo(null, 0, 0);
        page.Rest();
        WebInteraction.Click(page.View, (700, 500));
        page.Rest();
        Assert.Null(page.View.FocusedField);
        Assert.StartsWith("close", editor.Calls[^1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Zoom_and_scheme_reach_a_frame()
    {
        using NetworkPage page = _network.OpenFrame("x");

        page.View.SetZoom(2, 0, 0);
        page.View.ColorScheme = Darkraise.Css.CssColorScheme.Dark;
        page.Rest();

        Assert.Equal(
            "300 2 true",
            page.Frame().Eval("[innerWidth, devicePixelRatio, matchMedia('(prefers-color-scheme: dark)').matches].join(' ')")
        );
    }
}
