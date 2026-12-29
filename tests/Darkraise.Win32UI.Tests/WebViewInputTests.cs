using Darkraise.Layout.Painting;
using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// The WebView control's input on Linux (UX-1 to UX-9): the page under it is the real one, measured with the box font.
[Collection("ThemeManager")]
public sealed class WebViewInputTests
{
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkDown = 0x28;
    private const int VkA = 0x41;
    private const int VkC = 0x43;
    private const int Vk0 = 0x30;
    private const int VkOemPlus = 0xBB;
    private const int VkOemMinus = 0xBD;

    private const string Tall = "<div id=top style='height: 10px'></div><div style='height: 5000px'></div>";

    public WebViewInputTests() => ThemeManager.Initialize();

    [Fact]
    public void A_page_that_asks_to_print_is_reported_until_someone_listens()
    {
        using var web = new WebViewHarness().Load("<p id=l onclick='print()'>Print</p>");
        web.Click("#l");
        Assert.Contains(
            web.View.Report.Items,
            item => item.Message.StartsWith("window.print() did nothing", StringComparison.Ordinal)
        );

        int asked = 0;
        void Count(object? sender, EventArgs e) => asked += ReferenceEquals(sender, web.View) ? 1 : 100;
        web.View.PrintRequested += Count;
        web.Click("#l");
        web.Load("<p id=l onclick='print()'>Print</p>");
        web.Click("#l");
        Assert.Equal(2, asked);

        web.View.PrintRequested -= Count;
        web.Click("#l");
        Assert.Equal(2, asked);
    }

    [Fact]
    public void A_prompt_shows_no_more_of_a_question_than_leaves_its_buttons_on_the_screen()
    {
        Assert.Equal("Your name?", WebViewHost.PromptQuestion("Your name?"));
        Assert.Equal(new string('x', 600) + "…", WebViewHost.PromptQuestion(new string('x', 4096)));
        Assert.Equal(
            "a" + string.Concat(Enumerable.Repeat("\na", 11)) + "…",
            WebViewHost.PromptQuestion(string.Join('\n', Enumerable.Repeat("a", 50)))
        );
        foreach (string end in new[] { "\r", "\r\n", "\v", "\f", "\u0085", "\u2028", "\u2029" })
            Assert.Equal(
                "a" + string.Concat(Enumerable.Repeat(end + "a", 11)) + "…",
                WebViewHost.PromptQuestion(string.Join(end, Enumerable.Repeat("a", 50)))
            );
        Assert.Equal(new string('x', 599) + "…", WebViewHost.PromptQuestion(new string('x', 599) + "\U0001F600"));
    }

    [Fact]
    public void A_click_on_a_link_raises_NavigationRequested_with_the_resolved_location()
    {
        using var web = new WebViewHarness().Load("<p><a id=l href='other.html'>Go there</a></p>");
        var requests = new List<WebNavigationEventArgs>();
        web.View.NavigationRequested += (_, e) => requests.Add(e);

        web.Click("#l");

        WebNavigationEventArgs request = Assert.Single(requests);
        Assert.Equal("other.html", request.Href);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "other.html"), request.Location);
        Assert.False(request.NewWindow);
    }

    [Fact]
    public void Ctrl_click_and_a_middle_click_ask_for_a_new_window()
    {
        using var web = new WebViewHarness().Load("<p><a id=l href='other.html'>Go there</a></p>");
        var requests = new List<WebNavigationEventArgs>();
        web.View.NavigationRequested += (_, e) => requests.Add(e);

        web.Held = WebModifiers.Control;
        web.Click("#l");
        web.Held = WebModifiers.None;
        web.Click("#l", MouseButton.Middle);

        Assert.Equal([true, true], requests.Select(r => r.NewWindow));
    }

    [Fact]
    public void A_fragment_link_scrolls_the_page_and_raises_nothing()
    {
        using var web = new WebViewHarness().Load(
            "<a id=l href='#end'>Down</a><div style='height: 3000px'></div><h2 id=end>End</h2><div style='height: 3000px'></div>"
        );
        var requests = new List<WebNavigationEventArgs>();
        web.View.NavigationRequested += (_, e) => requests.Add(e);

        web.Click("#l");

        Assert.Empty(requests);
        Assert.Equal(0, web.View.BoxOf("#end")!.Value.Y);
    }

    [Fact]
    public void A_click_toggles_a_checkbox_and_a_second_click_clears_it()
    {
        using var web = new WebViewHarness().Load("<input type=checkbox id=c>");

        web.Click("#c");
        Assert.True(web.Page.FocusedField!.IsChecked);
        web.Click("#c");
        Assert.False(web.Page.FocusedField!.IsChecked);
    }

    [Fact]
    public void A_wheel_notch_scrolls_three_lines_of_css_pixels_at_any_zoom()
    {
        using var web = new WebViewHarness().Load(Tall);

        Assert.True(web.Wheel((100, 100), -120));
        Assert.Equal(-48, web.View.BoxOf("#top")!.Value.Y);

        web.View.Zoom = 2;
        web.Settle();
        web.Wheel((100, 100), -120);
        Assert.Equal(-96 * 2, web.View.BoxOf("#top")!.Value.Y);
    }

    // WM_MOUSEHWHEEL is positive to the right; the window also calls a Shift+wheel horizontal, positive away from the user.
    [Theory]
    [InlineData(120, KeyModifiers.None, 48)]
    [InlineData(-120, KeyModifiers.Shift, 48)]
    [InlineData(-120, KeyModifiers.None, 0)]
    public void A_horizontal_wheel_scrolls_the_way_it_points(int delta, KeyModifiers modifiers, float expected)
    {
        using WebViewHarness web = new WebViewHarness().Load("<div style='width: 2000px; height: 50px'></div>");

        web.Wheel((10, 10), delta, modifiers, horizontal: true);

        Assert.Equal(expected, web.View.Frame!.ScrollX);
    }

    [Fact]
    public void A_navigation_handler_may_unload_the_view()
    {
        using WebViewHarness web = new WebViewHarness().Load("<a id=a href='https://example.com/'>link</a>");
        web.View.NavigationRequested += (_, _) =>
        {
            web.View.Source = "other.html";
            web.View.Source = null;
        };

        web.Click("#a");
        Assert.Null(web.View.Page);

        web.Load("<a id=a href='https://example.com/'>link</a>");
        Assert.True(web.View.ClickElement("#a"));
        Assert.Null(web.View.Page);

        const string leavesOnPress = "<p id=a onmousedown=\"location = 'https://example.com/'\">text</p>";
        web.Load(leavesOnPress);
        Assert.True(web.View.ClickElement("#a"));
        Assert.Null(web.View.Page);
        web.Load(leavesOnPress);
        Assert.True(web.View.SelectElements("#a", "#a"));
        Assert.Null(web.View.Page);
    }

    [Fact]
    public void A_wheel_at_the_top_is_left_to_the_parent()
    {
        using var web = new WebViewHarness().Load(Tall);

        Assert.False(web.Wheel((100, 100), 120));
    }

    // A touchpad sends a notch in parts: Chrome steps where their sum, rounded, comes to one.
    [Fact]
    public void Ctrl_wheel_in_parts_of_a_notch_steps_the_zoom_once_a_notch()
    {
        using var web = new WebViewHarness().Load(Tall);
        var zooms = new List<double>();
        for (int i = 0; i < 6; i++)
        {
            Assert.True(web.Wheel((100, 100), 30, KeyModifiers.Ctrl));
            zooms.Add(Math.Round(web.View.Zoom, 2));
        }
        Assert.Equal([1, 1.1, 1.1, 1.1, 1.1, 1.25], zooms);

        web.Wheel((100, 100), -360, KeyModifiers.Ctrl);
        Assert.Equal(1.1, web.View.Zoom, 6);
    }

    [Theory]
    [InlineData("a\nb\n", "a\r\nb\r\n")]
    [InlineData("a\r\nb", "a\r\nb")]
    [InlineData("a\rb", "a\r\nb")]
    public void Copied_lines_end_as_Windows_programs_expect(string text, string expected) =>
        Assert.Equal(expected, WebView.ForClipboard(text));

    [Fact]
    public void Ctrl_wheel_steps_the_zoom_through_the_levels_and_raises_ZoomChanged()
    {
        using var web = new WebViewHarness().Load(Tall);
        int changes = 0;
        web.View.ZoomChanged += (_, _) => changes++;

        web.Wheel((100, 100), 120, KeyModifiers.Ctrl);
        Assert.Equal(1.1, web.View.Zoom, 6);
        web.Wheel((100, 100), -120, KeyModifiers.Ctrl);
        web.Wheel((100, 100), -120, KeyModifiers.Ctrl);
        Assert.Equal(0.9, web.View.Zoom, 6);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void Ctrl_plus_minus_and_zero_step_and_reset_the_zoom()
    {
        using var web = new WebViewHarness().Load(Tall);

        Assert.True(web.Key(VkOemPlus, WebModifiers.Control));
        Assert.True(web.Key(VkOemPlus, WebModifiers.Control));
        Assert.Equal(1.25, web.View.Zoom, 6);
        web.Key(VkOemMinus, WebModifiers.Control);
        Assert.Equal(1.1, web.View.Zoom, 6);
        web.Key(Vk0, WebModifiers.Control);
        Assert.Equal(1, web.View.Zoom, 6);
    }

    [Fact]
    public void Zoom_scales_the_page_s_boxes_into_the_control()
    {
        using var web = new WebViewHarness().Load("<div id=a style='margin-left: 10px; width: 50px; height: 20px'></div>");

        web.View.Zoom = 1.5;
        web.Settle();

        Assert.Equal(new Rectangle(15, 0, 75, 30), web.View.BoxOf("#a"));
    }

    [Fact]
    public void Arrow_down_end_and_home_scroll_the_page()
    {
        using var web = new WebViewHarness().Load(Tall);

        Assert.True(web.Key(VkDown));
        Assert.Equal(-40, web.View.BoxOf("#top")!.Value.Y);
        web.Key(VkEnd);
        Assert.Equal(-(5010 - 300), web.View.BoxOf("#top")!.Value.Y);
        web.Key(VkHome);
        Assert.Equal(0, web.View.BoxOf("#top")!.Value.Y);
    }

    [Fact]
    public void A_drag_selects_text_and_ctrl_c_copies_it_as_plain_text()
    {
        using var web = new WebViewHarness().Load("<p id=a style='margin: 0'>Alpha beta</p><p id=b style='margin: 0'>Gamma</p>");
        Rectangle a = web.View.BoxOf("#a")!.Value;
        Rectangle b = web.View.BoxOf("#b")!.Value;

        web.View.OnMouseDown(MouseButton.Left, a.X + 2, a.Y + a.Height / 2);
        web.View.OnMouseMove(b.X + 5 * 16 - 2, b.Y + b.Height / 2);
        web.View.OnMouseUp(MouseButton.Left, b.X + 5 * 16 - 2, b.Y + b.Height / 2);
        web.Settle();
        Assert.True(web.Key(VkC, WebModifiers.Control));

        Assert.Equal("Alpha beta\nGamma", web.View.SelectedText);
        Assert.Equal(["Alpha beta\r\nGamma"], web.Copied);
    }

    [Fact]
    public void A_text_a_script_copies_has_the_line_ends_of_Windows_programs()
    {
        var copied = new List<string>();
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
        try
        {
            using var view = new WebView
            {
                ClipboardSetter = text =>
                {
                    copied.Add(text);
                    return true;
                },
            };
            Assert.True(view.Host.SetClipboardText("a\r\nb\nc"));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
        Assert.Equal(["a\r\nb\r\nc"], copied);
    }

    [Fact]
    public void A_second_press_soon_after_on_the_same_spot_selects_a_word()
    {
        using var web = new WebViewHarness().Load("<p id=a style='margin: 0'>Alpha beta gamma</p>");
        Rectangle a = web.View.BoxOf("#a")!.Value;
        (int X, int Y) beta = (a.X + 8 * 16, a.Y + a.Height / 2);

        web.Click(beta);
        web.Host.Advance(TimeSpan.FromMilliseconds(100));
        web.Click(beta);

        Assert.Equal("beta", web.View.SelectedText);
    }

    [Fact]
    public void A_press_after_the_double_click_time_starts_over()
    {
        using var web = new WebViewHarness().Load("<p id=a style='margin: 0'>Alpha beta gamma</p>");
        Rectangle a = web.View.BoxOf("#a")!.Value;
        (int X, int Y) beta = (a.X + 8 * 16, a.Y + a.Height / 2);

        web.Click(beta);
        web.Host.Advance(TimeSpan.FromMilliseconds(600));
        web.Click(beta);

        Assert.Equal("", web.View.SelectedText);
    }

    [Fact]
    public void Ctrl_a_selects_the_page()
    {
        using var web = new WebViewHarness().Load("<p style='margin: 0'>One</p><p style='margin: 0'>Two</p>");

        web.Key(VkA, WebModifiers.Control);

        Assert.Equal("One\nTwo", web.View.SelectedText);
    }

    [Fact]
    public void Tab_moves_the_focus_through_the_page_in_order_and_then_out_of_the_control()
    {
        using var web = new WebViewHarness().Load(
            "<a id=one href='a.html'>One</a> <button id=two>Two</button> <span tabindex=-1 id=skip>No</span> "
                + "<input type=checkbox id=three>"
        );

        Assert.True(web.View.WantsTabKey);
        var order = new List<string?>();
        for (int i = 0; i < 3; i++)
        {
            web.Key(VkTab);
            order.Add(web.Page.FocusedElement?.Id);
        }
        web.Key(VkTab);

        Assert.Equal(["one", "two", "three"], order);
        Assert.Equal([false], web.FocusLeft);
        Assert.Null(web.Page.FocusedElement);
    }

    [Fact]
    public void The_control_shows_its_focus_ring_until_an_element_of_the_page_has_the_focus()
    {
        using var web = new WebViewHarness().Load("<button id=one>One</button>");
        Assert.Null(web.View.CurrentBoxStyle.FocusRing);

        web.View.IsFocusVisible = true;
        Assert.NotNull(web.View.CurrentBoxStyle.FocusRing);

        web.Key(VkTab);
        Assert.Equal("one", web.Page.FocusedElement?.Id);
        Assert.Null(web.View.CurrentBoxStyle.FocusRing);

        web.Key(VkTab);
        Assert.Null(web.Page.FocusedElement);
        Assert.NotNull(web.View.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void A_zoomed_page_is_painted_at_the_controls_place_in_its_window()
    {
        using var web = new WebViewHarness().Load("<div style='background:rgb(255,0,0);width:40px;height:20px'></div>");
        web.View.Zoom = 1.5;
        web.Settle();

        var context = new RecordingDrawingContext();
        context.Translate(100, 50);
        web.View.OnPaintContent(context, new Rectangle(10, 20, 400, 300));

        RecordingDrawingContext.RecordedRect box = Assert.Single(
            context.Rects,
            r => r.Color == new Darkraise.Win32UI.Graphics.Color(255, 0, 0)
        );
        Assert.Equal((110f, 70f), (box.X, box.Y));
    }

    [Theory]
    [InlineData(1, 111)]
    [InlineData(1.25f, 111.2f)]
    [InlineData(1.5f, 111.3333f)]
    public void A_page_begins_on_a_whole_device_pixel(float scale, float left)
    {
        using var web = new WebViewHarness().Load("<div style='background:rgb(255,0,0);width:40px;height:20px'></div>");
        var window = new Window();
        window.Add(web.View);
        window.SetScalesForTest(scale, zoom: 1);

        var context = new RecordingDrawingContext();
        context.Translate(100, 50);
        web.View.OnPaintContent(context, new Rectangle(11, 20, 400, 300));

        RecordingDrawingContext.RecordedRect box = Assert.Single(
            context.Rects,
            r => r.Color == new Darkraise.Win32UI.Graphics.Color(255, 0, 0)
        );
        Assert.Equal(left, box.X, 0.001f);
    }

    [Fact]
    public void Shift_tab_leaves_backwards_from_the_first_element()
    {
        using var web = new WebViewHarness().Load("<button id=one>One</button>");

        web.Key(VkTab);
        web.Key(VkTab, WebModifiers.Shift);

        Assert.Equal([true], web.FocusLeft);
    }

    [Fact]
    public void Enter_on_a_focused_link_navigates_and_space_toggles_a_focused_checkbox()
    {
        using var web = new WebViewHarness().Load("<a id=l href='x.html'>X</a><input type=checkbox id=c>");
        var requests = new List<WebNavigationEventArgs>();
        web.View.NavigationRequested += (_, e) => requests.Add(e);

        web.Key(VkTab);
        web.Key(VkReturn);
        web.Key(VkTab);
        web.Key(VkSpace);

        Assert.Single(requests);
        Assert.True(web.Page.FocusedField!.IsChecked);
    }

    [Fact]
    public void The_cursor_follows_the_page_hand_over_a_link_i_beam_over_text_arrow_elsewhere()
    {
        using var web = new WebViewHarness().Load(
            "<p id=t style='margin: 0'>Text</p><a id=l href='x.html'>Link</a><div id=e style='height: 50px'></div>"
        );

        web.Move(web.Centre("#l"));
        Assert.Equal(CursorType.Hand, web.View.CurrentCursor);
        Assert.Equal(CursorType.Hand, web.View.Cursor);
        Rectangle text = web.View.BoxOf("#t")!.Value;
        web.Move((text.X + 20, text.Y + text.Height / 2));
        Assert.Equal(CursorType.IBeam, web.View.CurrentCursor);
        web.Move(web.Centre("#e"));
        Assert.Equal(CursorType.Arrow, web.View.CurrentCursor);
    }

    [Fact]
    public void A_click_on_a_select_opens_its_popup_at_its_box_and_a_choice_sets_it()
    {
        using var web = new WebViewHarness().Load(
            "<select id=s><option>Low</option><option>Mid</option><option>High</option></select>"
        );
        web.Click("#s");

        (FormFieldState field, Rectangle at) = Assert.Single(web.Popups);
        Rectangle box = web.View.BoxOf("#s")!.Value;
        Assert.True(
            at.X >= box.X && at.Right <= box.Right && at.Bottom <= box.Bottom && at.Bottom >= box.Bottom - 2,
            $"{at} in {box}"
        );
        web.View.ChooseOption(field, 2);
        web.Settle();
        Assert.Equal(2, field.SelectedIndex);
    }

    [Fact]
    public void Enter_space_and_alt_down_open_a_focused_select_s_popup()
    {
        using var web = new WebViewHarness().Load("<select id=s><option>Low</option><option>Mid</option></select>");

        web.Key(VkTab);
        web.Key(VkReturn);
        web.Key(VkSpace);
        web.Key(VkDown, WebModifiers.Alt);

        Assert.Equal(3, web.Popups.Count);
    }

    [Fact]
    public void A_click_in_a_text_field_opens_the_editor_over_it_scaled_by_the_zoom()
    {
        using var web = new WebViewHarness();
        var editor = new RecordingFieldEditor();
        web.View.FieldEditor = editor;
        web.Load("<input id=f style='margin-left: 20px' value='Hi'>");
        web.View.Zoom = 2;
        web.Settle();

        web.Click("#f");

        Assert.Equal("open f", Assert.Single(editor.Calls));
        Rectangle content = web.View.ToControl(editor.Placement!.Bounds);
        Rectangle box = web.View.BoxOf("#f")!.Value;
        Assert.True(content.X > box.X && content.Right < box.Right);
    }

    [Fact]
    public void A_theme_switch_changes_the_colour_scheme_the_page_sees()
    {
        using var web = new WebViewHarness().Load(
            "<style>#x { height: 10px } @media (prefers-color-scheme: dark) { #x { height: 30px } }</style><div id=x></div>"
        );
        ThemeManager.SetMode(ThemeMode.Light);
        web.View.OnThemeChanged();
        web.Settle();
        Assert.Equal(10, web.View.BoxOf("#x")!.Value.Height);

        ThemeManager.SetMode(ThemeMode.Dark);
        web.View.OnThemeChanged();
        web.Settle();
        Assert.Equal(30, web.View.BoxOf("#x")!.Value.Height);
    }

    [Fact]
    public void A_page_loads_with_the_motion_the_system_is_set_to()
    {
        using var motion = new MotionSettingsScope(enabled: true);
        using var web = new WebViewHarness().Load(
            "<style>#x { height: 10px } @media (prefers-reduced-motion: reduce) { #x { height: 30px } }</style><div id=x></div>"
        );
        Assert.Equal(10, web.View.BoxOf("#x")!.Value.Height);

        MotionSettingsScope.Set(enabled: false);
        web.View.Reload();
        web.Settle();
        Assert.Equal(30, web.View.BoxOf("#x")!.Value.Height);
    }

    [Fact]
    public void With_no_page_the_control_paints_the_theme_surface_and_nothing_else()
    {
        using var web = new WebViewHarness();
        var context = new RecordingDrawingContext();

        web.View.OnPaintContent(context, web.View.LocalContentBox());

        RecordingDrawingContext.RecordedRect fill = Assert.Single(context.Rects);
        Assert.Equal(ThemeManager.Current.SurfaceBase, fill.Color);
        Assert.Empty(context.Texts);
    }

    [Fact]
    public void A_missing_file_raises_LoadFailed_and_shows_the_empty_picture()
    {
        using var web = new WebViewHarness();
        var failures = new List<WebLoadFailedEventArgs>();
        web.View.LoadFailed += (_, e) => failures.Add(e);
        string missing = Path.Combine(Path.GetTempPath(), "darkraise-webview-missing", "page.html");

        web.View.Source = missing;
        web.Settle();

        WebLoadFailedEventArgs failure = Assert.Single(failures);
        Assert.Equal(missing, failure.Path);
        Assert.False(string.IsNullOrEmpty(failure.Reason));
        Assert.Null(web.View.Frame);
    }

    [Fact]
    public void A_failed_load_takes_the_page_shown_before_away_and_lets_the_mouse_go()
    {
        using var web = new WebViewHarness().Load("<title>Old</title><a id=a href='#b'>old page</a>");
        (int x, int y) = web.Centre("#a");
        web.View.OnMouseDown(MouseButton.Left, x, y);

        web.View.Source = Path.Combine(Path.GetTempPath(), "darkraise-webview-missing", "page.html");
        web.Settle();
        web.View.OnMouseUp(MouseButton.Left, x, y);

        var context = new RecordingDrawingContext();
        web.View.OnPaintContent(context, web.View.LocalContentBox());
        Assert.Equal(ThemeManager.Current.SurfaceBase, Assert.Single(context.Rects).Color);
        Assert.Empty(context.Texts);
        Assert.Equal("", web.View.Title);
        Assert.False(web.View.HasMouseCapture);
    }

    [Fact]
    public void Ctrl_Enter_on_a_link_asks_for_a_new_window()
    {
        using var web = new WebViewHarness().Load("<a id=a href='other.html'>link</a>");
        var requests = new List<bool>();
        web.View.NavigationRequested += (_, e) => requests.Add(e.NewWindow);
        web.View.FocusElement("#a");

        Assert.True(web.Key(VkReturn, WebModifiers.Control));

        Assert.Equal([true], requests);
    }

    [Fact]
    public void A_theme_switch_recolours_the_selection()
    {
        ThemeManager.SetMode(ThemeMode.Light);
        using var web = new WebViewHarness().Load("<p>Selected text</p>");
        web.View.SelectAll();
        web.Settle();
        Assert.Contains(Selection(ThemeManager.Current.TextSelectionFill), Fills());

        ThemeManager.SetMode(ThemeMode.Dark);
        web.View.OnThemeChanged();
        web.Settle();

        Assert.Contains(Selection(ThemeManager.Current.TextSelectionFill), Fills());

        IEnumerable<DisplayColor> Fills() => web.View.Frame!.Items.OfType<FillItem>().Select(fill => fill.Color);
        static DisplayColor Selection(Darkraise.Win32UI.Graphics.Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
    }

    [Fact]
    public void The_page_paints_through_the_control_with_its_canvas_inside_the_content_box()
    {
        using var web = new WebViewHarness().Load("<div style='height: 20px; background: rgb(255, 0, 0)'></div>");
        var context = new RecordingDrawingContext();

        web.View.OnPaintContent(context, web.View.LocalContentBox());

        Assert.Contains(context.Rects, r => r.Color == new Darkraise.Win32UI.Graphics.Color(255, 0, 0));
    }

    [Fact]
    public void Scrolling_shows_the_page_scrollbar_for_a_second()
    {
        using var web = new WebViewHarness().Load(Tall);
        web.Wheel((100, 100), -120);

        Assert.True(web.View.ScrollbarShown);
        web.Advance(TimeSpan.FromMilliseconds(1100));
        Assert.False(web.View.ScrollbarShown);

        web.View.AlwaysShowScrollbars = true;
        Assert.True(web.View.ScrollbarShown);
    }

    [Fact]
    public void The_host_helpers_hover_click_focus_and_select_by_selector()
    {
        using var web = new WebViewHarness().Load(
            "<style>a:hover { color: rgb(255, 0, 0) }</style><p id=a style='margin: 0'>First line</p>"
                + "<p id=b style='margin: 0'>Second</p><a id=l href='x.html'>Link</a><button id=btn>B</button>"
        );
        var requests = new List<WebNavigationEventArgs>();
        web.View.NavigationRequested += (_, e) => requests.Add(e);

        Assert.True(web.View.HoverElement("#l"));
        Assert.Equal(CursorType.Hand, web.View.CurrentCursor);
        Assert.True(web.View.ClickElement("#l"));
        Assert.Single(requests);
        Assert.True(web.View.FocusElement("#btn"));
        Assert.Equal("btn", web.Page.FocusedElement?.Id);
        Assert.True(web.View.SelectElements("#a", "#b"));
        Assert.Equal("First line\nSecond", web.View.SelectedText);
        Assert.False(web.View.HoverElement("#missing"));
    }

    // What the page's scripts heard, as "type key".
    private const string Heard =
        "<script>var log = []; for (const t of ['keydown', 'keyup', 'input', 'click', 'pointercancel']) "
        + "addEventListener(t, e => { log.push(e.type + (e.key ? ' ' + e.key : '')); document.title = log.join(', '); }, true);</script>";

    [Fact]
    public void The_page_hears_letters_lone_modifiers_and_releases()
    {
        using var web = new WebViewHarness().Load("<p>text</p>" + Heard);

        Assert.False(web.Key(VkA));
        web.View.OnKeyUp(VkA);
        web.Key(0x10, WebModifiers.Shift);
        web.Key(VkA, WebModifiers.Shift);
        web.Key(VkC, WebModifiers.Control);

        Assert.Equal("keydown a, keyup a, keydown Shift, keydown A, keydown c", web.View.Title);
    }

    // Ctrl with + (zoom) and C (copy), and Tab past the last element, are the control's only when no script takes them.
    [Fact]
    public void A_key_a_script_refuses_is_not_the_controls_either()
    {
        using var web = new WebViewHarness().Load(
            "<p id=p>text</p><button id=b>b</button><script>onkeydown = e => e.preventDefault();</script>"
        );
        web.View.SelectElements("#p", "#p");
        web.View.FocusElement("#b");

        Assert.True(web.Key(VkOemPlus, WebModifiers.Control));
        Assert.True(web.Key(VkC, WebModifiers.Control));
        Assert.True(web.Key(VkTab));

        Assert.Equal(1, web.View.Zoom);
        Assert.Empty(web.Copied);
        Assert.Empty(web.FocusLeft);
        Assert.Equal("b", web.Page.FocusedElement!.Id);
    }

    // Ctrl+Tab turns the pages of a tab control around the view, and Ctrl+Alt is no Ctrl.
    [Theory]
    [InlineData(VkTab, WebModifiers.Control)]
    [InlineData(Vk0, WebModifiers.Control | WebModifiers.Alt)]
    [InlineData(VkC, WebModifiers.Control | WebModifiers.Alt)]
    public void A_chord_that_is_not_the_views_goes_on_to_its_parents(int key, WebModifiers modifiers)
    {
        using var web = new WebViewHarness().Load("<button>b</button>");
        web.View.Zoom = 2;

        Assert.False(web.Key(key, modifiers));

        Assert.Equal(2, web.View.Zoom);
        Assert.Empty(web.FocusLeft);
        Assert.Null(web.Page.FocusedElement);
    }

    [Fact]
    public void PressKey_types_its_character_and_releases_the_key()
    {
        using var web = new WebViewHarness();
        web.View.UsesLiveEditor = false;
        web.Load("<input id=t value=a>" + Heard);
        web.View.FocusElement("#t");

        Assert.True(web.View.PressKey("b"));
        Assert.True(web.View.PressKey("\U0001F600"));
        Assert.True(web.View.PressKey("Backspace"));
        web.View.PressKey("c", WebModifiers.Control);

        Assert.Equal("ab", web.Page.FocusedField!.Value);
        Assert.StartsWith("keydown b, input, keyup b, keydown \U0001F600, input, keyup", web.View.Title);
        Assert.EndsWith("keydown Backspace, input, keyup Backspace, keydown c, keyup c", web.View.Title);
    }

    // A character outside the basic plane comes as two messages, and half of one is no text.
    [Fact]
    public void The_two_halves_of_a_character_are_typed_as_one()
    {
        using var web = new WebViewHarness();
        web.View.UsesLiveEditor = false;
        web.Load("<input id=t>" + Heard);
        web.View.FocusElement("#t");

        foreach (char c in "\uDE00\uD83D\uDE00\uD83Dx")
            web.View.OnChar(c);

        Assert.Equal("\U0001F600x", web.Page.FocusedField!.Value);
        Assert.Equal("input, input", web.View.Title);
    }

    // A message box opened in the press takes the capture, and the release goes to it.
    [Fact]
    public void A_press_whose_capture_is_lost_clicks_nothing()
    {
        using var web = new WebViewHarness().Load("<button id=b>b</button>" + Heard);
        (int x, int y) = web.Centre("#b");

        web.View.OnMouseDown(MouseButton.Left, x, y);
        web.View.OnMouseCaptureLost();
        web.View.OnMouseUp(MouseButton.Left, x, y);

        Assert.Equal("pointercancel", web.View.Title);
    }

    [Fact]
    public void SetFieldValue_edits_a_field_as_the_user_does()
    {
        using var web = new WebViewHarness().Load(
            "<input id=r type=range value=50><output id=o></output>"
                + "<script>var n = 0; r = document.querySelector('#r'); r.oninput = r.onchange = () => document.title = ++n + ' ' + r.value;</script>"
        );

        Assert.True(web.View.SetFieldValue("#r", "30"));
        Assert.Equal("2 30", web.View.Title);
        Assert.False(web.View.SetFieldValue("#o", "1"));
        Assert.False(web.View.SetFieldValue("#missing", "1"));
    }

    [Fact]
    public void Scripts_run_unless_the_host_turns_them_off()
    {
        const string Page = "<title>markup</title><script>document.title = 'script';</script>";
        using var web = new WebViewHarness().Load(Page);
        Assert.Equal("script", web.View.Title);

        web.View.RunsScripts = false;
        web.Load(Page);

        Assert.Equal("markup", web.View.Title);
        Assert.Equal(PageIssueKind.Script, Assert.Single(web.View.Report.Items).Kind);
    }

    [Fact]
    public void PressKey_runs_a_dom_key_as_the_keyboard_does()
    {
        using var web = new WebViewHarness().Load(Tall);

        Assert.True(web.View.PressKey("ArrowDown"));
        web.Settle();

        Assert.Equal(-40, web.View.BoxOf("#top")!.Value.Y);
    }

    private sealed class RecordingFieldEditor : IFieldEditorHost
    {
        internal List<string> Calls { get; } = [];

        internal FieldEditorPlacement? Placement { get; private set; }

        public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
        {
            Calls.Add("open " + field.Element.Id);
            Placement = placement;
        }

        public void CloseEditor(FormFieldState field) => Calls.Add("close " + field.Element.Id);

        public void OpenOptions(FormFieldState field, DisplayRect bounds) => Calls.Add("options " + field.Element.Id);
    }

    // Ctrl and the wheel are the page's first, as Ctrl+= is: a page that enlarges a picture itself keeps the page's zoom.
    // A zoom keeps the point under the pointer where it is, and nothing else scrolls.
    [Theory]
    [InlineData("e.preventDefault()", 1, 0)]
    [InlineData("0", 1.1, 100 - 100 / 1.1)]
    public void Ctrl_wheel_zooms_unless_the_page_refuses_it(string listener, double zoom, double scrolled)
    {
        using var web = new WebViewHarness().Load(
            Tall
                + "<script>addEventListener('wheel', e => { document.title = e.ctrlKey + ' ' + e.deltaY; LISTENER; }, { passive: false });</script>".Replace(
                    "LISTENER",
                    listener
                )
        );

        Assert.True(web.Wheel((100, 100), 120, KeyModifiers.Ctrl));

        Assert.Equal(zoom, web.View.Zoom, 6);
        Assert.Equal("true -48", web.View.Title);
        Assert.Equal(scrolled, web.View.Frame!.ScrollY, 3);
    }

    // As in a browser, a drag goes on until its own button is up, whatever other button is pressed meanwhile.
    [Fact]
    public void Another_button_does_not_end_a_drag()
    {
        using var web = new WebViewHarness().Load(
            Tall
                + "<script>const log = []; for (const t of ['pointerdown', 'pointermove', 'pointerup']) addEventListener(t, e => { log.push(e.buttons); document.title = log.join(' '); });</script>"
        );

        web.View.OnMouseDown(MouseButton.Left, 100, 100);
        web.View.OnMouseDown(MouseButton.Right, 100, 100);
        web.View.OnMouseUp(MouseButton.Right, 100, 100);
        web.Move((120, 100));
        web.View.OnMouseUp(MouseButton.Left, 120, 100);
        web.Settle();

        Assert.Equal("1 3 1 1 0", web.View.Title);
    }

    [Fact]
    public void Dragging_a_range_moves_its_thumb_and_changes_it_once_on_release()
    {
        using var web = new WebViewHarness().Load(
            "<style>input { width: 200px; margin: 20px }</style><input id=r type=range value=0>"
                + "<script>const log = []; for (const t of ['input', 'change']) addEventListener(t, e => { log.push(t[0] + e.target.value); document.title = log.join(' '); });</script>"
        );
        Rectangle box = web.View.BoxOf("#r")!.Value;
        int y = box.Y + box.Height / 2;

        web.View.OnMouseDown(MouseButton.Left, box.X, y);
        web.Move((box.X + 100, y));
        // Past the view's edge the range stays at its end.
        web.Move((box.Right + 300, y));
        web.View.OnMouseUp(MouseButton.Left, box.Right + 300, y);
        web.Settle();

        Assert.Equal("i50 i100 c100", web.View.Title);
        Assert.Equal("100", web.Page.FocusedField!.Value);
    }

    [Fact]
    public void A_title_a_script_sets_after_the_load_is_told()
    {
        using var web = new WebViewHarness();
        var titles = new List<string>();
        web.View.TitleChanged += (_, _) => titles.Add(web.View.Title);

        web.Load(
            "<title>First</title><script>document.title = 'Script'; setTimeout(() => document.title = 'Later', 100);</script>"
        );
        Assert.Empty(titles);
        web.Run(TimeSpan.FromMilliseconds(200));

        Assert.Equal(["Later"], titles);
    }
}
