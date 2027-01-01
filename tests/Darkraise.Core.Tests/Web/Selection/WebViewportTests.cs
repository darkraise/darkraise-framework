using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Selection;

// Zoom and the viewport (UX-6, UX-8), scrolling keys and the wheel (UX-1, UX-2), hover and the cursor (UX-7).
[Trait("Category", "Webview")]
public sealed class WebViewportTests
{
    private const string Tall =
        "<style>body { margin: 0 } #x { height: 10px }</style><div id=x></div><div style='height: 5000px'></div>";

    [Fact]
    public void Zoom_divides_the_viewport_and_media_queries_follow_it()
    {
        (WebPage page, _) = Open(Tall + "<style>@media (max-width: 700px) { #x { height: 33px } }</style>");
        using (page)
        {
            page.SetViewport(1280, 800);
            Assert.Equal(1280, Assert.IsType<DisplayList>(page.Update()).Width);
            Assert.Equal(10, Box(page, "#x").Height);

            page.Zoom = 2;
            DisplayList frame = Assert.IsType<DisplayList>(page.Update());
            Assert.Equal(640, frame.Width);
            Assert.Equal(400, frame.Height);
            Assert.Equal(33, Box(page, "#x").Height);
        }
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(5.5)]
    [InlineData(double.NaN)]
    public void A_zoom_outside_a_quarter_to_five_times_is_refused(double zoom)
    {
        (WebPage page, _) = Open(Tall);
        using (page)
            Assert.Throws<ArgumentOutOfRangeException>(() => page.Zoom = zoom);
    }

    [Fact]
    public void A_zoom_about_a_point_keeps_the_document_under_it()
    {
        (WebPage page, _) = Open(Tall);
        using (page)
        {
            page.ScrollBy(0, 1000);
            page.Update();
            // The document point under (0, 100) is 1,100; at twice the zoom the same host point is 50 CSS pixels down.
            page.SetZoom(2, 0, 100);
            Assert.Equal(1050, Assert.IsType<DisplayList>(page.Update()).ScrollY);
        }
    }

    // Chrome 150: the box is 21.6 px high at 1.25 and 21 1/3 px at 1.5, the zoom counting as the display's scale does.
    [Theory]
    [InlineData(1.0, 1.0, 22)]
    [InlineData(1.25, 1.0, 21.6f)]
    [InlineData(1.0, 1.5, 21.333333f)]
    [InlineData(1.25, 1.2, 21.333333f)]
    public void A_border_is_whole_pixels_of_the_zoomed_display(double deviceScale, double zoom, float height)
    {
        (WebPage page, _) = Open("<style>#b { height: 20px; border: 1px solid }</style><div id=b></div>" + Tall);
        using (page)
        {
            page.ScrollBy(0, 1000);
            page.Update();
            page.SetViewport(800, 600, deviceScale);
            page.Zoom = zoom;
            page.Update();
            Assert.Equal(height, Box(page, "#b").Height, 0.001f);
            Assert.Equal(1000, page.Frame!.ScrollY, 0.01f);
        }
    }

    // Chromium 159's widths in device pixels: the page's zoom leaves the scrollbar a text area keeps room for as it is, and does
    // not make the arrow of a select smaller.
    [Theory]
    [InlineData(1.0, 0.5, 50, 38)]
    [InlineData(1.5, 0.5, 78, 57)]
    [InlineData(1.0, 1.5, 120, 93)]
    [InlineData(1.5, 1.5, 183, 140)]
    public void A_fields_scrollbar_and_arrow_have_the_displays_scale(double deviceScale, double zoom, float area, float select)
    {
        (WebPage page, _) = Open(
            "<style>textarea, select { margin: 0; padding: 0; border: 0; font-size: 14px }</style>"
                + "<textarea id=a cols=5></textarea><select id=s><option>Abc</select>"
        );
        using (page)
        {
            page.SetViewport(800, 600, deviceScale);
            page.Zoom = zoom;
            page.Update();
            float ratio = (float)(deviceScale * zoom);
            Assert.Equal(area, Box(page, "#a").Width * ratio, 0.05f);
            Assert.Equal(select, Box(page, "#s").Width * ratio, 0.05f);
        }
    }

    [Theory]
    [InlineData(1.0, 1)]
    [InlineData(1.0, -1)]
    [InlineData(0.25, -1)]
    [InlineData(5.0, 1)]
    [InlineData(1.2, 1)]
    public void Zoom_steps_through_the_fixed_list(double from, int direction)
    {
        double[] steps = [0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5];
        double expected =
            direction > 0
                ? steps.FirstOrDefault(step => step > from + 1e-9, 5)
                : steps.LastOrDefault(step => step < from - 1e-9, 0.25);
        Assert.Equal(expected, WebZoom.Step(from, direction));
    }

    [Fact]
    public void A_linked_sheet_whose_media_first_matches_after_a_zoom_is_read()
    {
        using var folder = new TempFolder();
        folder.Write("narrow.css", "#x { height: 33px }");
        string path = folder.Write("page.html", Tall + "<link rel=stylesheet media='(max-width: 700px)' href='narrow.css'>");
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(Options(), host);
        using (page)
        {
            Task<WebLoadResult> load = page.LoadAsync(path);
            host.RunUntilIdle();
            Assert.True(load.IsCompletedSuccessfully);
            page.Update();
            Assert.Equal(10, Box(page, "#x").Height);

            page.Zoom = 2;
            page.Update();
            host.RunUntilIdle();
            page.Update();
            Assert.Equal(33, Box(page, "#x").Height);
        }
    }

    // overflow: hidden scrolls by script alone, each axis on its own.
    [Theory]
    [InlineData("overflow: hidden", 0, 100)]
    [InlineData("overflow-x: auto; overflow-y: hidden", 0, 100)]
    [InlineData("overflow: auto", 100, 0)]
    [InlineData("overflow-x: auto", 100, 0)]
    [InlineData("overflow-x: hidden", 100, 0)]
    public void The_wheel_scrolls_only_boxes_the_user_can_scroll(string overflow, float box, float pageTo)
    {
        (WebPage page, _) = Open(
            $"<style>#c {{ width: 100px; height: 100px; {overflow} }} #c div {{ width: 500px; height: 500px }}</style>"
                + "<div id=c><div></div></div>"
                + Tall
        );
        using (page)
        {
            Assert.True(Wheel(page, (50, 50), 100));
            page.Update();
            Assert.Equal(box, page.Layout!.ScrollerOf(Element(page, "#c"))!.ScrollY);
            Assert.Equal(pageTo, page.Frame!.ScrollY);
        }
    }

    [Fact]
    public void A_colour_scheme_switch_restyles_a_page_that_queries_it()
    {
        (WebPage page, _) = Open(Tall + "<style>@media (prefers-color-scheme: dark) { #x { height: 44px } }</style>");
        using (page)
        {
            page.ColorScheme = CssColorScheme.Dark;
            Assert.NotNull(page.Update());
            Assert.Equal(44, Box(page, "#x").Height);
        }
    }

    [Fact]
    public void A_switch_to_less_motion_restyles_a_page_that_queries_it()
    {
        (WebPage page, _) = Open(Tall + "<style>@media (prefers-reduced-motion: reduce) { #x { height: 44px } }</style>");
        using (page)
        {
            Assert.False(page.PrefersReducedMotion);
            page.PrefersReducedMotion = true;
            Assert.NotNull(page.Update());
            Assert.Equal(44, Box(page, "#x").Height);
            page.PrefersReducedMotion = false;
            page.Update();
            Assert.Equal(10, Box(page, "#x").Height);
        }
    }

    [Fact]
    public void Images_are_wanted_at_their_drawn_size_in_device_pixels()
    {
        (WebPage page, _) = Open("<img src='a.png' width=200 height=100>");
        using (page)
        {
            ImageItem item = page.Frame!.Items.OfType<ImageItem>().Single();
            Assert.Equal((200, 100), page.Images!.DrawnSize(item));
            page.SetViewport(800, 600, deviceScale: 1.5);
            page.Zoom = 2;
            page.Update();
            item = page.Frame!.Items.OfType<ImageItem>().Single();
            Assert.Equal((600, 300), page.Images!.DrawnSize(item));
            // 200 * 1.1 is a little more than 220.
            page.Zoom = 1;
            page.SetViewport(800, 600, deviceScale: 1.1);
            page.Update();
            item = page.Frame!.Items.OfType<ImageItem>().Single();
            Assert.Equal((220, 110), page.Images!.DrawnSize(item));
        }
    }

    [Theory]
    [InlineData("ArrowDown", WebModifiers.None, 1040)]
    [InlineData("ArrowUp", WebModifiers.None, 960)]
    [InlineData("PageDown", WebModifiers.None, 1525)]
    [InlineData("PageUp", WebModifiers.None, 475)]
    [InlineData(" ", WebModifiers.None, 1525)]
    [InlineData(" ", WebModifiers.Shift, 475)]
    [InlineData("Home", WebModifiers.None, 0)]
    [InlineData("End", WebModifiers.None, 4410)]
    public void Keys_scroll_the_page(string key, WebModifiers modifiers, float expected)
    {
        (WebPage page, _) = Open(Tall);
        using (page)
        {
            page.ScrollBy(0, 1000);
            Assert.True(Key(page, key, modifiers));
            Assert.Equal(expected, Assert.IsType<DisplayList>(page.Update()).ScrollY);
        }
    }

    [Fact]
    public void The_wheel_scrolls_the_innermost_scroller_then_its_ancestor()
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0 } #s { height: 100px; overflow: auto }</style>"
                + "<div id=s><div style='height: 150px'></div></div><div style='height: 5000px'></div>"
        );
        using (page)
        {
            (float X, float Y) inside = Centre(page, "#s");
            Assert.True(Wheel(page, inside, 48));
            DisplayList frame = Assert.IsType<DisplayList>(page.Update());
            Assert.Equal(0, frame.ScrollY);
            Assert.Equal(48, frame.Items.OfType<PushScrollItem>().First(item => item.Element?.Id == "s").ScrollY);

            // 2 pixels are left in the scroller; then the page takes the wheel.
            Wheel(page, inside, 48);
            Wheel(page, inside, 48);
            frame = Assert.IsType<DisplayList>(page.Update());
            Assert.Equal(50, frame.Items.OfType<PushScrollItem>().First(item => item.Element?.Id == "s").ScrollY);
            Assert.Equal(48, frame.ScrollY);

            // A new layout keeps the scroller's offset.
            page.Zoom = 1.5;
            frame = Assert.IsType<DisplayList>(page.Update());
            Assert.Equal(50, frame.Items.OfType<PushScrollItem>().First(item => item.Element?.Id == "s").ScrollY);
        }
    }

    // Chrome 150: seventeen lines of 22.5 pixels in 300 end at 83 at a scale of 1, and where nothing is left to scroll, a hair
    // of rounding included, the page takes the wheel and the keys.
    [Theory]
    [InlineData("max-height: 300px; font: 15px/1.5 monospace", 17, 1.0, 83)]
    [InlineData("max-height: 300px; font: 15px/1.5 monospace", 17, 1.25, 82.4f)]
    [InlineData("max-height: 300px; font: 15px/1.5 monospace", 17, 1.5, 82.66667f)]
    [InlineData("max-height: 300px; font: 15px/1.5 monospace", 17, 1.75, 82.28571f)]
    [InlineData("padding: 16px; font: 14px/1.6 monospace", 11, 1.0, 0)]
    [InlineData("padding: 16px; font: 14px/1.6 monospace", 11, 1.25, 0)]
    [InlineData("padding: 16px; font: 14px/1.6 monospace", 11, 1.5, 0)]
    [InlineData("padding: 16px; font: 13px/1.45 monospace", 7, 1.75, 0)]
    [InlineData("padding: 16px; font: 14px/1.4 monospace", 7, 1.25, 0)]
    public void A_scroller_at_its_end_leaves_the_wheel_and_the_keys_to_the_page(string style, int lines, double scale, float end)
    {
        string text = string.Join('\n', Enumerable.Repeat("code", lines));
        (WebPage page, _) = Open(
            $"<style>body {{ margin: 0 }} pre {{ margin: 0; overflow: auto; {style} }}</style>"
                + $"<pre id=s tabindex=0>{text}</pre><div style='height: 5000px'></div>"
        );
        using (page)
        {
            page.SetViewport(1280, 800, scale);
            page.Update();
            (float X, float Y) inside = Centre(page, "#s");
            page.ScrollTo("#s", 0, 1000);
            page.Update();
            LayoutBox scroller = page.Layout!.ScrollerOf(Element(page, "#s"))!;
            Assert.Equal(end, scroller.ScrollY, 0.001f);
            Assert.Equal(end > 0, scroller.ScrollHeight > scroller.ClientHeight);
            Assert.True(Wheel(page, inside, 48));
            page.Update();
            Assert.Equal(48, page.Frame!.ScrollY, 0.5f);

            page.ScrollBy(0, -1000);
            page.Update();
            Click(page, "#s");
            Assert.True(Key(page, "PageDown"));
            page.Update();
            Assert.Equal(end, page.Layout!.ScrollerOf(Element(page, "#s"))!.ScrollY, 0.001f);
            Assert.True(page.Frame!.ScrollY > 600);
        }
    }

    // Chrome 150: twenty steps of 0.4 pixels, as a touchpad moved slowly sends them, scroll 8 at any scale.
    [Theory]
    [InlineData(1.0, "#s")]
    [InlineData(1.25, "#s")]
    [InlineData(1.5, "#s")]
    [InlineData(1.0, "#below")]
    [InlineData(1.5, "#below")]
    [InlineData(0.25, "#below")]
    public void Wheel_steps_of_less_than_a_device_pixel_add_up(double scale, string over)
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0 } #s { height: 100px; overflow: auto }</style>"
                + "<div id=s><div style='height: 500px'></div></div><div id=below style='height: 5000px'></div>"
        );
        using (page)
        {
            page.SetViewport(1280, 800, scale);
            page.Update();
            (float X, float Y) at = over == "#s" ? Centre(page, "#s") : (50, 300);
            for (int i = 0; i < 20; i++)
                Assert.True(Wheel(page, at, 0.4f));
            page.Update();
            float scrolled = over == "#s" ? page.Layout!.ScrollerOf(Element(page, "#s"))!.ScrollY : page.Frame!.ScrollY;
            Assert.Equal(8, scrolled, 0.001f);

            for (int i = 0; i < 20; i++)
                Wheel(page, at, -0.4f);
            page.Update();
            Assert.Equal(0, over == "#s" ? page.Layout!.ScrollerOf(Element(page, "#s"))!.ScrollY : page.Frame!.ScrollY);
        }
    }

    // Chrome 150, in device pixels: 0.5 reads 1, 1.5 reads 2 and 10.5 reads 11.
    [Theory]
    [InlineData(1.0, 0.5f, 1f)]
    [InlineData(1.0, 1.5f, 2f)]
    [InlineData(1.0, 2.5f, 3f)]
    [InlineData(1.0, 10.5f, 11f)]
    [InlineData(1.0, 10.49f, 10f)]
    [InlineData(1.25, 0.5f, 0.8f)]
    [InlineData(2.0, 0.25f, 0.5f)]
    [InlineData(2.0, 1.25f, 1.5f)]
    public void An_offset_between_two_device_pixels_goes_to_the_next(double scale, float to, float expected)
    {
        (WebPage page, _) = Open(Tall);
        using (page)
        {
            page.SetViewport(1280, 800, scale);
            page.Update();
            page.ScrollTo(null, 0, to);
            Assert.Equal(expected, Assert.IsType<DisplayList>(page.Update()).ScrollY);
        }
    }

    [Fact]
    public void Moving_the_pointer_hovers_and_leaving_unhovers()
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0 } #h { height: 50px } #h:hover { height: 60px }</style><div id=h></div>"
        );
        using (page)
        {
            Move(page, (10, 10));
            page.Update();
            Assert.Equal(60, Box(page, "#h").Height);
            page.DispatchPointer(new WebPointerEvent(WebPointerAction.Leave, 0, 0));
            page.Update();
            Assert.Equal(50, Box(page, "#h").Height);
        }
    }

    [Theory]
    [InlineData("#link", "pointer")]
    [InlineData("#text", "text")]
    [InlineData("#help", "help")]
    [InlineData("#empty", "default")]
    [InlineData("#field", "text")]
    [InlineData("#check", "default")]
    public void The_cursor_follows_css_and_what_is_under_the_pointer(string selector, string cursor)
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0; font: 16px/20px sans-serif } div { height: 30px }</style>"
                + "<div><a id=link href='x.html'>link</a></div><div id=text>words</div>"
                + "<div id=help style='cursor: help'>help</div><div id=empty></div>"
                + "<input id=field><input id=check type=checkbox>"
        );
        using (page)
        {
            (float X, float Y) at = selector is "#link" or "#text"
                ? At(page, selector == "#link" ? "link" : "words", 1)
                : Centre(page, selector);
            Move(page, at);
            Assert.Equal(cursor, page.Cursor);
        }
    }

    [Theory]
    [InlineData("#in", "Outer")]
    [InlineData("#own", "Two\nlines")]
    [InlineData("#none", null)]
    [InlineData("#plain", null)]
    [InlineData("#shape", "The dot")]
    [InlineData("#other", "A drawing")]
    public void The_hovered_title_is_that_of_the_nearest_element_with_one(string selector, string? title)
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0 } div { height: 20px } svg { display: block }</style><div title=Outer><div id=in></div></div>"
                + "<div title=Outer><div id=own title='Two\nlines'></div></div><div title=Outer><div id=none title=''></div></div>"
                + "<div id=plain></div><svg width=40 height=20 title=no><title>A drawing</title>"
                + "<rect id=shape width=20 height=20><title> The\n dot </title></rect><rect id=other x=20 width=20 height=20 /></svg>"
        );
        using (page)
        {
            Assert.Null(page.HoveredTitle);
            Move(page, Centre(page, selector));
            Assert.Equal(title, page.HoveredTitle);
            page.DispatchPointer(new WebPointerEvent(WebPointerAction.Leave, 0, 0));
            Assert.Null(page.HoveredTitle);
        }
    }

    [Fact]
    public void A_fragment_link_shows_what_hides_its_target_until_it_is_found()
    {
        (WebPage page, _) = Open(
            "<details id=d><summary>s</summary><div id=u hidden=until-found><p id=t>x</p></div></details><a id=go href='#t'>go</a>"
                + "<div style='height: 2000px'></div>"
        );
        using (page)
        {
            Click(page, "#go");
            page.Update();
            Assert.True(page.Document!.GetElementById("d")!.HasAttribute("open"));
            Assert.False(page.Document.GetElementById("u")!.HasAttribute("hidden"));
            Assert.True(Box(page, "#t").Height > 0);
        }
    }

    [Fact]
    public void A_fragment_link_scrolls_its_target_under_its_scroll_margin_and_sets_target()
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0 } #t { scroll-margin-top: 30px } :target { color: rgb(255, 0, 0) }</style>"
                + "<a id=go href='#t'>go</a><div style='height: 2000px'></div><h2 id=t>T</h2><div style='height: 2000px'></div>"
        );
        using (page)
        {
            float top = Box(page, "#t").Y;
            Click(page, "#go");
            Assert.Equal(MathF.Floor(top - 30 + 0.5f), Assert.IsType<DisplayList>(page.Update()).ScrollY);
            Assert.Equal("rgb(255, 0, 0)", Computed(page, "#t", "color"));
        }
    }

    [Fact]
    public void Fragments_find_ids_then_named_anchors_and_the_empty_and_top_fragments_scroll_to_the_top()
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0 }</style><div style='height: 2000px'></div><a name=n>n</a>"
                + "<div style='height: 2000px'></div>"
        );
        using (page)
        {
            float top = Box(page, "a[name=n]").Y;
            Assert.False(page.ScrollToFragment("missing"));
            Assert.True(page.ScrollToFragment("n"));
            Assert.Equal(top, Assert.IsType<DisplayList>(page.Update()).ScrollY);
            Assert.True(page.ScrollToFragment("top"));
            Assert.Equal(0, Assert.IsType<DisplayList>(page.Update()).ScrollY);
            page.ScrollBy(0, 100);
            Assert.True(page.ScrollToFragment(""));
            Assert.Equal(0, Assert.IsType<DisplayList>(page.Update()).ScrollY);
        }
    }

    // A dialog in CSS alone closes this way.
    [Fact]
    public void A_fragment_that_names_nothing_ends_the_target_and_leaves_the_scroll_offset()
    {
        (WebPage page, _) = Open(
            "<style>#m { display: none; margin-top: 900px } #m:target { display: block; height: 900px }</style>"
                + "<a id=go href='#m'>go</a><p id=m><a id=x href='#/close'>x</a>"
        );
        using (page)
        {
            Click(page, "#go");
            float at = Assert.IsType<DisplayList>(page.Update()).ScrollY;
            Assert.True(at > 0);
            Assert.Equal("block", Computed(page, "#m", "display"));
            Assert.False(page.ScrollToFragment("/close"));
            page.Update();
            Assert.Equal("none", Computed(page, "#m", "display"));
            Click(page, "#go");
            page.Update();
            page.ScrollBy(0, -20);
            page.Update();
            Click(page, "#x");
            page.Update();
            Assert.Equal("none", Computed(page, "#m", "display"));
        }
    }

    // What a skip link leads to; the target may be hidden until it is the target.
    [Theory]
    [InlineData("<p id=t tabindex=-1>t", "t", true)]
    [InlineData("<style>#t { display: none } #t:target { display: block }</style><p id=t tabindex=0>t", "t", true)]
    [InlineData("<p id=t>t", null, true)]
    [InlineData("<p>t", "go", false)]
    public void A_fragment_moves_the_focus_to_its_target_or_clears_it(string target, string? focused, bool found)
    {
        (WebPage page, _) = Open($"<a id=go href='#t'>go</a>{target}");
        using (page)
        {
            Assert.True(page.FocusElement("#go"));
            Key(page, "Enter");
            Assert.Equal(focused, page.FocusedElement?.Id);
            Assert.Equal(found, page.ScrollToFragment("t"));
            Assert.True(page.FocusElement("#go"));
            Assert.True(page.ScrollToFragment("top"));
            Assert.Equal("go", page.FocusedElement?.Id);
        }
    }

    [Fact]
    public void Other_links_ask_the_host_to_navigate()
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0; font: 16px/20px sans-serif }</style>"
                + "<p><a id=file href='other.html#part'>file</a></p><p><a id=web href='https://example.com/a'>web</a></p>"
        );
        using (page)
        {
            var requests = new List<(string Location, bool NewWindow)>();
            page.NavigationRequested += (_, e) => requests.Add((e.Location, e.NewWindow));

            Click(page, "#file");
            Click(page, Centre(page, "#web"), modifiers: WebModifiers.Control);
            Click(page, Centre(page, "#web"), button: WebPointerButton.Middle);
            Key(page, "Tab", WebModifiers.Shift);
            Key(page, "Enter");
            Assert.True(Key(page, "Enter", WebModifiers.Control));

            string file = Path.Combine(AppContext.BaseDirectory, "other.html") + "#part";
            Assert.Equal(
                [(file, false), ("https://example.com/a", true), ("https://example.com/a", true), (file, false), (file, true)],
                requests
            );
        }
    }

    // The keys scroll what the user is in, the page's own scrolling locked or not, and tell the host when nothing moved.
    [Theory]
    [InlineData("#in", "PageDown", "87 0", true)]
    [InlineData("#in", "End", "920 0", true)]
    [InlineData("#in", "ArrowUp", "0 0", false)]
    [InlineData("#locked", "PageDown", "0 525", true)]
    [InlineData("#out", "ArrowDown", "0 40", true)]
    [InlineData("#area", "PageDown", "0 0 area", true)]
    public void Keys_scroll_the_innermost_container_that_can_move(string pressed, string key, string expected, bool used)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body, p { margin: 0 } div { height: 100px } p { height: 20px } .tall { height: 1000px }</style>"
                + "<div id=s style='overflow: auto'><p id=in>text</p><p class=tall></p></div>"
                + "<div style='overflow: hidden'><p id=locked>text</p><p class=tall></p></div><p id=out>text</p>"
                + "<textarea id=area readonly rows=2>1\n2\n3\n4\n5\n6\n7</textarea><p class=tall></p><p class=tall></p>"
        );
        Click(page.View, pressed);
        Assert.Equal(used, Key(page.View, key));
        page.View.Update();
        Assert.Equal(expected, page.Eval("s.scrollTop + ' ' + scrollY + (area.scrollTop > 0 ? ' area' : '')"));
    }

    [Theory]
    [InlineData("body { overflow: hidden }", 0)]
    [InlineData("html { overflow-y: hidden }", 0)]
    [InlineData("body { overflow-x: hidden }", 48)]
    public void A_page_whose_overflow_is_hidden_scrolls_by_script_alone(string css, float expected)
    {
        using Scripted.Page page = Scripted.Open($"<style>{css}</style><div style='height: 3000px'></div>");
        Assert.Equal(expected > 0, Wheel(page.View, (100, 100), 48));
        Assert.Equal(expected > 0, Key(page.View, "ArrowUp"));
        Assert.Equal("30", page.Eval("(scrollTo(0, 30), scrollY)"));
    }
}
