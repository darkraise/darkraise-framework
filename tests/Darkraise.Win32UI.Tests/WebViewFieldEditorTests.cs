using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Rectangle = Darkraise.Win32UI.Layout.Rectangle;

namespace Darkraise.Win32UI.Tests;

// The live editor over a focused text field (plan D14) in a window's focus order, without a window handle.
[Collection("ThemeManager")]
public sealed class WebViewFieldEditorTests : IDisposable
{
    private const int VkBack = 0x08;
    private const int VkTab = 0x09;
    private const int VkShift = 0x10;
    private const int VkProcessKey = 0xE5;

    private readonly WebViewHarness _web = new();
    private readonly Button _before = new() { Text = "Before" };
    private readonly Button _after = new() { Text = "After" };
    private readonly InputRouter _router;

    public WebViewFieldEditorTests()
    {
        ThemeManager.Initialize();
        var window = new Window();
        window.Add(_before);
        window.Add(_web.View);
        window.Add(_after);
        _before.ArrangeOverride(new Rectangle(0, 300, 80, 20));
        _after.ArrangeOverride(new Rectangle(100, 300, 80, 20));
        // As in a window that is shown: the focus order passes over anything else.
        foreach (Control control in new Control[] { _before, _web.View, _after })
            control.IsVisualNode = true;
        _router = new InputRouter(window);
        window.SetInputRouterForTest(_router);
        _web.View.MoveFocusOut = reverse => _router.MoveFocusInTabOrder(reverse);
    }

    public void Dispose() => _web.Dispose();

    private void Focus(string selector)
    {
        Assert.True(_web.View.FocusElement(selector));
        _web.Settle();
    }

    private TextBox? Editor => _web.View.Children.OfType<TextBox>().SingleOrDefault();

    [Fact]
    public void Typing_in_the_editor_edits_the_field()
    {
        _web.Load("<input id=t value=ab>");
        Focus("#t");

        Assert.Same(Editor, _router.FocusedControl);
        Assert.Equal("ab", Editor!.Text);
        Assert.False(Editor.IsPassword);
        Editor.SimulateTypedTextForTest("abc");
        Assert.Equal("abc", _web.Page.FocusedField!.Value);
    }

    // The caret is where the EDIT has it, counted without the carriage returns the EDIT keeps in a text area.
    [Fact]
    public void An_edit_in_the_middle_of_a_text_area_keeps_its_caret_while_a_script_grows_the_field()
    {
        _web.Load(
            "<textarea id=t style='height: 40px'>one\ntwo</textarea><script>const t = document.querySelector('textarea');"
                + "t.oninput = () => { t.title = t.selectionStart + ' ' + t.value.length; t.style.height = '90px'; };</script>"
        );
        Focus("#t");
        TextBox editor = Editor!;
        int height = editor.Height;
        editor.SelectionOverrideForTest = (6, 6);

        editor.SimulateTypedTextForTest("one\ntXwo");
        _web.Settle();

        Assert.Same(editor, Editor);
        Assert.Same(editor, _router.FocusedControl);
        Assert.Equal(height + 50, editor.Height);
        Assert.Equal((5, 5), (_web.Page.FocusedField!.SelectionStart, _web.Page.FocusedField.SelectionEnd));
        Assert.Equal("5 8", _web.Page.FocusedElement!.GetAttributeValue("title"));
    }

    // The first line that shows is one place for the page and the editor, whichever moved it.
    [Fact]
    public void A_text_area_and_its_editor_scroll_together()
    {
        _web.Load(
            "<textarea id=t style='height: 40px; font: 16px/20px WebBox'></textarea>"
                + "<script>const t = document.querySelector('textarea'); t.value = 'x\\n'.repeat(20); const top = [];</script>"
        );
        Focus("#t");
        var editor = Assert.IsType<Textarea>(Editor);
        editor.FirstLineForTest = 0;

        Script("t.scrollTop = 100");
        Assert.Equal(5, editor.FirstLine);

        editor.FirstLineForTest = 7;
        editor.HostKeyUp!(VkTab);
        _web.Settle();
        Assert.Equal("140", Script("t.scrollTop"));
        Assert.Equal(7, editor.FirstLine);

        // Between two lines the editor shows the nearest and leaves the page where it is.
        Script("t.scrollTop = 49");
        Assert.Equal(2, editor.FirstLine);
        editor.HostKeyUp!(VkTab);
        Assert.Equal("49", Script("t.scrollTop"));

        Script("t.value = 'short'");
        Script("t.value = 'y\\n'.repeat(20)");
        Assert.Equal("0", Script("t.scrollTop"));
        Assert.Equal(0, editor.FirstLine);
    }

    private string Script(string source)
    {
        string value = _web.Page.Dom!.Engine.Evaluate(source).Value.ToString()!;
        _web.Settle();
        return value;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tab_past_the_page_s_only_field_leaves_the_control(bool reverse)
    {
        _web.Load("<input id=t>");
        Focus("#t");
        Assert.Same(Editor, _router.FocusedControl);

        _web.Held = reverse ? WebModifiers.Shift : WebModifiers.None;
        Assert.True(Editor!.OfferKeyToHost(VkTab));

        Assert.Same(reverse ? _before : _after, _router.FocusedControl);
        Assert.Null(Editor);
    }

    [Fact]
    public void Tab_to_an_element_that_is_not_text_gives_the_view_the_focus()
    {
        _web.Load("<input id=t><button id=b>b</button>");
        Focus("#t");

        Assert.True(Editor!.OfferKeyToHost(VkTab));

        Assert.Equal("b", _web.Page.FocusedElement!.Id);
        Assert.Same(_web.View, _router.FocusedControl);
    }

    // One text box all along, so that its caret, its undo and an open composition go on.
    [Fact]
    public void The_editor_follows_its_field_as_the_page_scrolls()
    {
        _web.Load(
            "<div style='height: 100px'></div><input id=t value=abcd style='display: block'><div style='height: 3000px'></div>"
        );
        Focus("#t");
        TextBox editor = Editor!;
        editor.Select(1, 2);
        int y = editor.Y;

        _web.Wheel((10, 200), -120);

        Assert.Same(editor, Editor);
        Assert.Equal(y - 48, editor.Y);
        Assert.Equal((1, 3), editor.SelectedRange);
        Assert.Equal((1f, true), (editor.Opacity, editor.IsHitTestVisible));
        Assert.Same(editor, _router.FocusedControl);
    }

    [Fact]
    public void An_editor_out_of_view_shows_nothing_and_comes_back_as_it_was()
    {
        _web.Load("<input id=t value=abcd style='display: block'><div style='height: 3000px'></div>");
        Focus("#t");
        TextBox editor = Editor!;
        editor.Select(1, 2);

        _web.Wheel((10, 200), -120);

        Assert.Same(editor, Editor);
        Assert.Equal((0f, false), (editor.Opacity, editor.IsHitTestVisible));
        Assert.Same(editor, _router.FocusedControl);
        Assert.Equal((1, 3), (_web.Page.FocusedField!.SelectionStart, _web.Page.FocusedField.SelectionEnd));

        _web.Wheel((10, 200), 120);

        Assert.Same(editor, Editor);
        Assert.Equal((1f, true), (editor.Opacity, editor.IsHitTestVisible));
        Assert.Same(editor, _router.FocusedControl);
        Assert.Equal((1, 3), editor.SelectedRange);
    }

    // The keys go on to the hidden editor, whose edits, and an input method's first key, bring its field into view.
    [Theory]
    [InlineData("key")]
    [InlineData("edit")]
    [InlineData("compose")]
    public void What_is_typed_into_a_hidden_editor_brings_its_field_into_view(string how)
    {
        _web.Load(
            "<input id=t value=ab><div style='height: 3000px'></div><script>let keys = '';"
                + "addEventListener('keydown', e => keys += e.key + ' ');</script>"
        );
        Focus("#t");
        TextBox editor = Editor!;
        _web.Wheel((10, 200), -1200);
        Assert.Equal(0, editor.Opacity);

        if (how == "edit")
            editor.SimulateTypedTextForTest("abc");
        else
            Assert.False(editor.OfferKeyToHost(how == "key" ? VkBack : VkProcessKey));
        _web.Settle();

        Assert.Same(editor, Editor);
        Assert.Equal(1, editor.Opacity);
        Assert.InRange(_web.View.BoxOf("#t")!.Value.Y, 0, 300);
        Assert.Equal(how == "edit" ? "abc" : "ab", _web.Page.FocusedField!.Value);
        Assert.Equal(how == "key" ? "Backspace " : "", Script("keys"));
    }

    // A press on the part of the field that still shows is the page's, which brings the editor back at its caret.
    [Fact]
    public void A_press_on_a_field_partly_in_view_shows_its_editor_again()
    {
        _web.Load("<input id=t value=abcd style='display: block; height: 100px'><div style='height: 3000px'></div>");
        Focus("#t");
        TextBox editor = Editor!;
        _web.Wheel((10, 200), -120);
        Assert.Equal(0, editor.Opacity);

        _web.Click((10, 20));

        Assert.Same(editor, Editor);
        Assert.Equal(1, editor.Opacity);
        Assert.Same(editor, _router.FocusedControl);
    }

    [Fact]
    public void Zoom_and_resize_hide_the_editor_and_show_it_again()
    {
        _web.Load("<div style='height: 200px'></div><input id=t style='display: block'><div style='height: 3000px'></div>");
        Focus("#t");
        TextBox editor = Editor!;

        _web.View.ArrangeOverride(new Rectangle(0, 0, 400, 150));
        Assert.Equal(0, editor.Opacity);
        _web.View.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        Assert.Equal(1, editor.Opacity);

        _web.View.Zoom = 2;
        Assert.Equal(0, editor.Opacity);
        _web.View.Zoom = 1;
        Assert.Equal(1, editor.Opacity);
        Assert.Same(editor, Editor);
        Assert.Same(editor, _router.FocusedControl);
    }

    [Fact]
    public void An_editor_that_follows_its_field_leaves_the_focus_elsewhere()
    {
        _web.Load("<div style='height: 100px'></div><input id=t><div style='height: 3000px'></div>");
        Focus("#t");
        _router.SetFocus(_after);

        _web.Wheel((10, 200), -120);
        Assert.Same(_after, _router.FocusedControl);
        _web.Wheel((10, 200), -1200);
        _web.Wheel((10, 200), 1320);
        Assert.Same(_after, _router.FocusedControl);
        Assert.Equal(1, Editor!.Opacity);
    }

    // The message loop takes Ctrl+A before the EDIT sees it.
    [Fact]
    public void Ctrl_A_in_the_editor_is_a_key_the_page_hears_and_may_refuse()
    {
        _web.Load("<input id=t value=abc><script>onkeydown = e => { document.title = e.key; e.preventDefault(); };</script>");
        Focus("#t");
        Editor!.Select(1, 0);
        _web.Held = WebModifiers.Control;

        Editor.SelectAllByKey('A');

        Assert.Equal("a", _web.View.Title);
        Assert.Equal((1, 1), Editor.SelectedRange);
    }

    [Fact]
    public void Selecting_everything_selects_the_text_of_the_field_being_edited()
    {
        _web.Load("<p>before</p><input id=t value=abc>");
        Focus("#t");
        Editor!.Select(1, 0);

        _web.View.SelectAll();

        Assert.Equal((0, 3), Editor.SelectedRange);
        Assert.Equal("", _web.View.SelectedText);
    }

    // Scripts read what the user selected: at the next key or press in the editor and once it is hidden or gone.
    [Fact]
    public void What_the_user_selects_in_the_editor_is_the_field_s()
    {
        _web.Load(
            "<input id=t value=abcdef><div style='height: 3000px'></div><script>const t = document.querySelector('#t');"
                + "let selects = 0; t.onselect = () => selects++;"
                + "const at = () => t.selectionStart + ' ' + t.selectionEnd;</script>"
        );
        Focus("#t");
        TextBox editor = Editor!;

        editor.Select(1, 2);
        editor.HostKeyUp!(VkShift);
        Assert.Equal("1 3 1", Script("at() + ' ' + selects"));
        editor.Select(2, 3);
        editor.HostPointer!(new HostPointerInput(HostPointerKind.Down, X: 5, Y: 5));
        editor.HostPointer!(new HostPointerInput(HostPointerKind.Up, X: 5, Y: 5));
        Assert.Equal("2 5 2", Script("at() + ' ' + selects"));

        // One a script set in the meantime is newer.
        _web.Page.Dom!.Engine.Evaluate("t.setSelectionRange(0, 1)");
        editor.HostKeyUp!(VkShift);
        _web.Settle();
        Assert.Equal((0, 1), editor.SelectedRange);

        editor.Select(3, 1);
        _web.Wheel((10, 200), -120);
        Assert.Equal(0, editor.Opacity);
        Assert.Equal("3 4", Script("at()"));
    }

    // Windows' EDIT cannot show a text it was made to hide.
    [Fact]
    public void A_password_the_page_shows_gets_an_editor_that_shows_it()
    {
        _web.Load("<input id=t type=password value=secret><script>const t = document.querySelector('#t');</script>");
        Focus("#t");
        TextBox hidden = Editor!;
        hidden.Select(1, 2);

        Script("t.type = 'text'");

        Assert.NotSame(hidden, Editor);
        Assert.False(Editor!.IsPassword);
        Assert.Same(Editor, _router.FocusedControl);
        Assert.Equal(("secret", (1, 3)), (Editor.Text, Editor.SelectedRange));
    }

    [Theory]
    [InlineData("a\r\nb\r\n", false, "a b")]
    [InlineData("a\n\nb", false, "a  b")]
    [InlineData("a\rb", false, "a b")]
    [InlineData("a\r\nb\rc\n", true, "a\nb\nc\n")]
    public void Text_is_pasted_as_in_Chrome(string text, bool isMultiLine, string expected) =>
        Assert.Equal(expected, WebFieldEditor.Pasted(text, isMultiLine));

    [Theory]
    [InlineData("input", "x\ry\r\n", "x y")]
    [InlineData("input", "x\r\ny\r\n", "x y")]
    [InlineData("textarea", "x\ry\r\n", "x\ny\n")]
    [InlineData("textarea", "x\r\ny\r\n", "x\ny\n")]
    public void A_paste_is_one_edit_of_the_field(string tag, string text, string expected)
    {
        _web.Load($"<{tag} id=t></{tag}><script>let edits = 0; addEventListener('input', () => edits++);</script>");
        Focus("#t");

        Assert.True(Editor!.PasteInterceptor!(text));
        _web.Settle();

        Assert.Equal((expected, expected), (Editor.Text, _web.Page.FocusedField!.Value));
        Assert.Equal("1", Script("edits"));
    }

    [Fact]
    public void A_press_in_the_editor_that_loses_the_mouse_is_no_click()
    {
        _web.Load(
            "<input id=t><script>const log = []; for (const e of ['mousedown', 'mouseup', 'click'])"
                + " addEventListener(e, () => { log.push(e); document.title = log.join(' '); });</script>"
        );
        Focus("#t");

        Editor!.HostPointer!(new HostPointerInput(HostPointerKind.Down, X: 5, Y: 5));
        Editor!.OnMouseCaptureLost();
        Editor!.HostPointer!(new HostPointerInput(HostPointerKind.Up, X: 5, Y: 5));

        Assert.Equal("mousedown", _web.View.Title);
    }

    // The page's title is the buttons it heard go down and up.
    private const string Buttons =
        "<script>const log = []; for (const [type, mark] of [['mousedown', '+'], ['mouseup', '-']])"
        + " addEventListener(type, e => { log.push('LM'[e.button] + mark); document.title = log.join(' '); });</script>";

    [Theory]
    [InlineData("M+ M-")]
    [InlineData("L+ M+ L- M-")]
    [InlineData("L+ M+ M- L-")]
    [InlineData("M+ L+ M- L-")]
    [InlineData("M+ L+ L- M-")]
    public void The_page_hears_each_button_over_the_editor_and_has_the_mouse_until_the_last_is_up(string presses)
    {
        _web.Load("<input id=t>" + Buttons);
        Focus("#t");
        (int x, int y) = (Editor!.X + 5, Editor.Y + 5);
        int down = 0;

        foreach (string press in presses.Split(' '))
        {
            MouseButton button = press[0] == 'L' ? MouseButton.Left : MouseButton.Middle;
            if (press[1] == '+')
            {
                _router.HandleMouseDown(button, x, y);
                down++;
            }
            else
            {
                _router.HandleMouseUp(button, x, y);
                down--;
            }
            Assert.Equal(down > 0, _router.CapturedControl is WebView or TextBox);
        }

        Assert.Equal(presses, _web.View.Title);
    }

    // The page hears nothing of the drag itself.
    [Theory]
    [InlineData(MouseButton.Left, MouseButton.Middle)]
    [InlineData(MouseButton.Middle, MouseButton.Left)]
    public void Another_button_during_a_drag_of_the_editor_s_scrollbar_is_heard_and_leaves_nobody_the_mouse(
        MouseButton first,
        MouseButton last
    )
    {
        _web.Load($"<textarea id=t style='height: 40px'>{new string('\n', 20)}</textarea>" + Buttons);
        Focus("#t");
        var editor = Assert.IsType<Textarea>(Editor);
        Rectangle track = editor.ScrollbarTrackForTest;
        (int x, int y) = (editor.X + track.X + track.Width / 2, editor.Y + track.Y + track.Height / 2);

        _router.HandleMouseDown(MouseButton.Left, x, y);
        Assert.Same(editor, _router.CapturedControl);
        _router.HandleMouseDown(MouseButton.Middle, x, y);
        _router.HandleMouseUp(first, x, y);
        Assert.NotNull(_router.CapturedControl);
        _router.HandleMouseUp(last, x, y);

        Assert.Null(_router.CapturedControl);
        Assert.Equal("M+ M-", _web.View.Title);
    }

    // The page never heard of the press, and so hears of no release.
    [Fact]
    public void A_drag_of_the_editor_s_scrollbar_ends_with_its_field()
    {
        _web.Load($"<textarea id=t style='height: 40px'>{new string('\n', 20)}</textarea>" + Buttons);
        Focus("#t");
        var editor = Assert.IsType<Textarea>(Editor);
        Rectangle track = editor.ScrollbarTrackForTest;
        (int x, int y) = (editor.X + track.X + track.Width / 2, editor.Y + track.Y + track.Height / 2);
        _router.HandleMouseDown(MouseButton.Left, x, y);
        Assert.Same(editor, _router.CapturedControl);

        Script("document.querySelector('#t').remove()");

        Assert.Null(Editor);
        Assert.Null(_router.CapturedControl);
        _router.HandleMouseUp(MouseButton.Left, x, y);
        Assert.Equal("", _web.View.Title);
    }

    // As where a host closes the page while its user selects text.
    [Fact]
    public void A_view_removed_during_a_press_in_the_editor_leaves_nobody_the_mouse()
    {
        _web.Load("<input id=t>");
        Focus("#t");
        (int x, int y) = _web.Centre("#t");
        _router.HandleMouseDown(MouseButton.Left, x, y);
        Assert.Same(Editor, _router.CapturedControl);

        ((ContainerControl)_web.View.Parent!).Remove(_web.View);

        Assert.Null(_router.CapturedControl);
    }

    [Fact]
    public void A_press_that_closes_the_editor_gives_it_no_focus()
    {
        _web.Load("<input id=t onmousedown='this.remove()'>");
        Focus("#t");
        TextBox editor = Editor!;
        (int x, int y) = _web.Centre("#t");
        _router.SetFocus(_before);

        _router.HandleMouseDown(MouseButton.Left, x, y);

        Assert.True(editor.IsDisposed);
        Assert.Same(_before, _router.FocusedControl);
    }

    // The box takes the mouse from the window, and the release goes to it.
    [Theory]
    [InlineData("<input id=t value=abcdef onfocus=\"alert('x')\">", false)]
    [InlineData("<input id=t value=abcdef onmousedown=\"alert('x')\">", true)]
    public void A_press_that_opens_a_message_box_leaves_nobody_the_mouse(string page, bool isOpen)
    {
        _web.Load(page);
        if (isOpen)
            Focus("#t");
        _web.Host.AlertShown = _ => _router.HandleCaptureLost();
        (int x, int y) = _web.Centre("#t");

        _router.HandleMouseDown(MouseButton.Left, x, y);
        _web.Settle();

        Assert.Equal("x", Assert.Single(_web.Host.Alerts));
        Assert.NotNull(Editor);
        Assert.Null(_router.CapturedControl);
    }

    // On its padding, where the editor does not lie. As in Chrome a press to the left of the text goes to its start.
    [Theory]
    [InlineData("<input id=t value=abcdef style='padding: 10px 14px'>")]
    [InlineData("<textarea id=t style='padding: 10px 14px'>abcdef</textarea>")]
    public void A_press_beside_the_open_editor_of_its_field_is_the_editor_s(string page)
    {
        _web.Load(page);
        Focus("#t");
        TextBox editor = Editor!;
        editor.Select(3, 0);

        _router.HandleMouseDown(MouseButton.Left, editor.X - 5, editor.Y + editor.Height / 2);

        Assert.Equal((0, 0), editor.SelectedRange);
        Assert.Same(editor, _router.FocusedControl);
        // The drag that selects from there.
        Assert.Same(editor, _router.CapturedControl);
    }

    // The caret stays in Chrome too. The release is the page's to hear, so the view has the mouse.
    [Fact]
    public void A_press_a_script_cancels_leaves_the_editor_s_caret()
    {
        _web.Load("<input id=t value=abcdef onmousedown='event.preventDefault()'>");
        Focus("#t");
        TextBox editor = Editor!;
        editor.Select(2, 0);

        _router.HandleMouseDown(MouseButton.Left, editor.X, editor.Y + 5);

        Assert.Equal((2, 2), editor.SelectedRange);
        Assert.Same(_web.View, _router.CapturedControl);
    }

    [Fact]
    public void A_press_elsewhere_that_gives_a_field_the_focus_selects_nothing_in_it()
    {
        _web.Load(
            "<span id=i style='cursor: default'>x</span><input id=t value=abcdef><script>document.querySelector('#i').onmousedown = e => {"
                + " e.preventDefault(); const t = document.querySelector('#t'); t.focus(); t.setSelectionRange(3, 3); };</script>"
        );
        (int x, int y) = _web.Centre("#i");

        _router.HandleMouseDown(MouseButton.Left, x, y);
        Assert.Same(_web.View, _router.CapturedControl);
        Editor!.OnMouseMove(-20, 5);

        Assert.Equal((3, 3), Editor.SelectedRange);
    }

    // The answer to an edit is the page's last word: Chrome selects each digit typed here, and the next takes its place.
    [Fact]
    public void What_an_input_listener_selects_the_editor_selects()
    {
        _web.Load("<input id=t oninput='this.select()'>");
        Focus("#t");

        Editor!.SimulateTypedTextForTest("7");
        _web.Settle();

        Assert.Equal((0, 1), Editor.SelectedRange);
    }

    // Without a window, where a capture is only noted.
    [Fact]
    public void The_press_that_opens_the_editor_goes_on_in_it()
    {
        using var web = new WebViewHarness().Load(
            "<input id=t value=abcdef><script>document.querySelector('#t').onclick = () => document.title = 'click';</script>"
        );
        (int x, int y) = web.Centre("#t");

        web.View.OnMouseDown(MouseButton.Left, x, y);

        TextBox editor = web.View.Children.OfType<TextBox>().Single();
        Assert.True(editor.HasMouseCapture);
        editor.OnMouseUp(MouseButton.Left, x - editor.X, y - editor.Y);
        Assert.False(editor.HasMouseCapture);
        Assert.Equal("click", web.View.Title);
    }

    [Fact]
    public void The_press_that_opens_the_editor_leaves_what_a_focus_listener_selected()
    {
        using var web = new WebViewHarness().Load("<input id=t value=abcdef onfocus='this.select()'>");
        (int x, int y) = web.Centre("#t");

        web.View.OnMouseDown(MouseButton.Left, x, y);
        TextBox editor = web.View.Children.OfType<TextBox>().Single();
        editor.OnMouseMove(x - editor.X + 40, y - editor.Y);

        Assert.Equal((0, 6), editor.SelectedRange);
    }

    // A popover brings the release to the view, where the button went down.
    [Fact]
    public void A_release_over_the_view_ends_the_press_the_editor_took_over()
    {
        using var web = new WebViewHarness().Load("<input id=t value=abcdef>");
        (int x, int y) = web.Centre("#t");

        web.View.OnMouseDown(MouseButton.Left, x, y);
        web.View.OnMouseUp(MouseButton.Left, x, y);
        TextBox editor = web.View.Children.OfType<TextBox>().Single();
        (int, int) selected = editor.SelectedRange;
        Assert.NotEqual((0, 0), selected);
        editor.OnMouseMove(-20, 5);

        Assert.Equal(selected, editor.SelectedRange);
    }

    [Fact]
    public void A_press_whose_field_the_page_removes_is_released_over_the_page()
    {
        using var web = new WebViewHarness().Load(
            "<input id=t><script>const t = document.querySelector('#t'); t.onmousedown = () => t.remove();"
                + "addEventListener('mouseup', () => document.title = 'up');</script>"
        );
        Assert.True(web.View.FocusElement("#t"));
        web.Settle();

        web.View.Children.OfType<TextBox>().Single().OnMouseDown(MouseButton.Left, 5, 5);
        web.Settle();

        Assert.Empty(web.View.Children.OfType<TextBox>());
        Assert.True(web.View.HasMouseCapture);
        web.View.OnMouseUp(MouseButton.Left, 5, 5);
        Assert.False(web.View.HasMouseCapture);
        Assert.Equal("up", web.View.Title);
    }

    // The page's text stays as it was when the editor takes it over, at every zoom.
    [Fact]
    public void The_editor_draws_in_the_page_s_font_colour_and_line_height_and_the_page_leaves_that_text_out()
    {
        _web.Load(
            "<textarea id=t style='font: bold 20px/30px Georgia; color: rgb(255,0,0)'>ab</textarea><p>cd</p><input id=e placeholder=ef>"
        );
        Focus("#t");

        var red = new Color(255, 0, 0);
        int bold = new WebTextFont("Georgia", 20, 700, Italic: false).FontStyle;
        Assert.Equal(new HostTextStyle("Georgia", 20, bold, red, 30), Editor!.HostText);
        Assert.Equal(["cd", "ef"], PageTexts());

        _web.View.Zoom = 2;
        Assert.Equal(new HostTextStyle("Georgia", 40, bold, red, 60), Editor!.HostText);

        // A placeholder is the page's to draw until something is typed.
        Focus("#e");
        Assert.Equal(["ab", "cd", "ef"], PageTexts());
        Editor!.SimulateTypedTextForTest("x");
        Assert.Equal(["ab", "cd"], PageTexts());
    }

    // The page learns of the user's caret at the next key or pointer event: a field that moves before that leaves it there.
    [Fact]
    public void A_field_that_moves_leaves_the_caret_the_user_placed_and_a_script_s_selection_is_taken()
    {
        _web.Load(
            "<div id=d style='height: 10px'></div><input id=t value=hello><script>const d = document.querySelector('#d');"
                + "setTimeout(() => { d.style.height = '40px'; }, 100);"
                + "setTimeout(() => { d.style.height = '60px'; document.querySelector('#t').setSelectionRange(1, 4); }, 200);</script>"
        );
        Focus("#t");
        TextBox editor = Editor!;
        int y = editor.Y;
        Assert.Equal((5, 5), editor.SelectedRange);
        editor.Select(2, 0);

        _web.Run(TimeSpan.FromMilliseconds(100));
        Assert.Same(editor, Editor);
        Assert.Equal(y + 30, editor.Y);
        Assert.Equal((2, 2), editor.SelectedRange);

        _web.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal((1, 4), editor.SelectedRange);
    }

    // A page may ask for any size: DirectWrite refuses none of a font, and a row of none has a text area draw one at every pixel.
    [Theory]
    [InlineData("font: 0px/0 Georgia", 1, 0, 1)]
    [InlineData("font: 5000px/1 Georgia", 1, 0, 5000)]
    [InlineData("font: 0.1px/0.01 Georgia", 1, 255, 1)]
    [InlineData("font: 10px/1e30px Georgia", 10, 255, 100_000)]
    [InlineData("font: 10px/1 Georgia; letter-spacing: 1e30px", 10, 255, 10)]
    public void The_editor_bounds_the_sizes_a_page_asks_for(string style, float size, byte alpha, float line)
    {
        _web.Load($"<input id=i style='{style}' value=ab><textarea id=t style='{style}'>ab</textarea>");
        foreach (string selector in new[] { "#i", "#t" })
        {
            Focus(selector);

            HostTextStyle look = Editor!.HostText!;
            Assert.Equal((size, alpha), (look.Size, look.Color.A));
            Assert.InRange(look.LineHeight, 1, line);
            Assert.InRange(look.LetterSpacing, 0, 100_000);
            PageTexts();
            Editor.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 100, 30));
        }
    }

    [Theory]
    [InlineData(10, 20f, 0f, 0f, 60f, 0, 3)]
    [InlineData(10, 20f, 0f, 50f, 90f, 2, 5)]
    [InlineData(2, 20f, 0f, 0f, 60f, 0, 2)]
    [InlineData(1_000_000, 1f, 0f, 500_000f, 500_800f, 500_000, 500_800)]
    [InlineData(10, 20f, 0f, 300f, 400f, 10, 10)]
    [InlineData(10, 20f, 0f, 60f, 60f, 0, 0)]
    [InlineData(10, float.NaN, 0f, 0f, 60f, 0, 0)]
    public void A_text_area_draws_the_rows_that_show(
        int count,
        float height,
        float origin,
        float top,
        float bottom,
        int start,
        int end
    ) => Assert.Equal((start, end), Textarea.VisibleRows(count, height, origin, top, bottom));

    [Theory]
    [InlineData(60f, 20.3f, 3)]
    [InlineData(57f, 20.3f, 2)]
    [InlineData(90f, 35.2f, 2)]
    [InlineData(10f, 20f, 1)]
    public void A_field_made_for_a_number_of_rows_holds_them(float height, float rowHeight, int rows) =>
        Assert.Equal(rows, Textarea.RowsIn(height, rowHeight));

    private string[] PageTexts()
    {
        var context = new RecordingDrawingContext();
        _web.View.OnPaintContent(context, new Rectangle(0, 0, 400, 300));
        return [.. context.ShapedDraws.Select(run => run.Text)];
    }

    // The field's own inset would shift the text to the right of the page's.
    [Fact]
    public void A_field_with_a_host_s_look_starts_its_text_at_its_edge_in_the_host_s_font()
    {
        var look = new HostTextStyle("Georgia", 20, 700 << 16, new Color(255, 0, 0), 30);
        foreach (
            TextBox field in new[]
            {
                new TextBox { Flat = true },
                new Textarea { Flat = true },
            }
        )
        {
            field.Text = "ab";
            field.HostText = look;
            var context = new RecordingDrawingContext();

            field.OnPaintContent(context, new Rectangle(5, 7, 200, 60));

            RecordingDrawingContext.RecordedText text = Assert.Single(context.Texts);
            Assert.Equal(("ab", "Georgia", 20f, 700 << 16), (text.Text, text.FontFamily, text.FontSize, text.FontStyle));
            Assert.Equal((look.Color, 5f, 7f, 200f), (text.Color, text.X, text.Y, text.W));
        }
    }

    [Fact]
    public void A_field_with_a_host_s_look_places_its_text_as_the_host_does()
    {
        var look = new HostTextStyle("Georgia", 20, 700 << 16, new Color(255, 0, 0), 30, Align: 1);
        Assert.Equal((150f, 0f), (look.Offset(200, 50), look.Offset(40, 50)));
        var field = new TextBox
        {
            Flat = true,
            Text = "ab",
            HostText = look,
        };
        var context = new RecordingDrawingContext();

        field.OnPaintContent(context, new Rectangle(5, 7, 200, 60));

        float width = context.MeasureText("ab", "Georgia", 20, 700 << 16, 200).Width;
        Assert.Equal(5 + 200 - width, Assert.Single(context.Texts).X, 0.01f);
    }

    // The recorder's letters are 0.6 em wide. As in Chrome 150 the space follows each letter and dot, and the value stays.
    [Theory]
    [InlineData("text", 1, "A 0, B 22, C 44")]
    [InlineData("text", 2, "A 0, B 44, C 88")]
    [InlineData("password", 1, "\u2022 0, \u2022 22, \u2022 44")]
    public void The_editor_shows_its_field_s_letter_spacing_and_case(string type, double zoom, string shown)
    {
        const string Style = "font: 20px/30px Georgia; letter-spacing: 10px; text-transform: uppercase";
        _web.Load($"<input id=t type={type} value=abc style='{Style}'>");
        _web.View.Zoom = zoom;
        Focus("#t");
        Editor!.SelectionOverrideForTest = (1, 2);
        var context = new RecordingDrawingContext();

        Editor.OnPaintContent(context, new Rectangle(0, 0, 200, 60));

        Assert.Equal(shown, string.Join(", ", context.Texts.Select(text => $"{text.Text} {(int)MathF.Round(text.X)}")));
        RecordingDrawingContext.RecordedRect fill = Assert.Single(
            context.Rects,
            rect => rect.Color == ThemeManager.Current.TextSelectionFill
        );
        Assert.Equal((22 * zoom, 22 * zoom), (Math.Round(fill.X), Math.Round(fill.W)));
        Assert.Equal("abc", _web.Page.FocusedField!.Value);
    }

    // Down then goes to the option after it, as in a browser, and not to the first.
    [Fact]
    public void A_select_s_list_opens_on_its_chosen_option()
    {
        _web.Load("<select id=s><option>one<option selected>two<option disabled>three</select>");
        FormFieldState select = _web.Page.FieldOf("#s")!;

        ContextMenu menu = _web.View.OptionsMenu(select);
        var popup = new MenuPopup(menu.Items, onDismiss: null);
        popup.Highlight(2);
        Assert.Equal(-1, popup.HighlightedIndexForTest);
        popup.Highlight(menu.OpensOn!.Value);

        Assert.Equal(1, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void A_password_is_hidden_while_it_is_typed()
    {
        _web.Load("<input id=p type=password value=secret>");
        Focus("#p");

        Assert.True(Editor!.IsPassword);
        // The page's own dot, Chrome's.
        Assert.Equal('\u2022', Editor.PasswordChar);
    }

    // Typing goes on in a search box of the host while the page behind it changes.
    [Theory]
    [InlineData("t.value = 'new'")]
    [InlineData("t.style.marginTop = '40px'")]
    [InlineData("u.focus()")]
    public void A_script_does_not_take_the_focus_from_another_control(string change)
    {
        _web.Load(
            $"<input id=t><input id=u><script>const [t, u] = document.querySelectorAll('input'); setTimeout(() => {{ {change}; }}, 100);</script>"
        );
        Focus("#t");
        _router.SetFocus(_before);

        _web.Run(TimeSpan.FromMilliseconds(200));

        Assert.Same(_before, _router.FocusedControl);
        Assert.NotNull(Editor);
        // Back in the page, the field is ready to type in.
        _router.SetFocus(_web.View);
        _web.Settle();
        Assert.Same(Editor, _router.FocusedControl);
    }

    [Theory]
    [InlineData("color: rgb(255, 0, 0)")]
    [InlineData("font-family: Georgia")]
    [InlineData("line-height: 21px; height: 60px")]
    public void The_editor_takes_a_look_the_page_gives_its_field_later(string style)
    {
        _web.Load(
            "<style>textarea { height: 60px; width: 100px }</style><textarea id=t>ab</textarea><script>setTimeout(() => {"
                + $" document.querySelector('#t').style.cssText = '{style}'; }}, 100);</script>"
        );
        Focus("#t");
        TextBox editor = Editor!;
        HostTextStyle? before = editor.HostText;

        _web.Run(TimeSpan.FromMilliseconds(200));

        Assert.Same(editor, Editor);
        Assert.NotEqual(before, editor.HostText);
    }

    // The editor is a control over the page, the pointer in it is still over the field: hover, moves and clicks go on.
    [Fact]
    public void The_pointer_in_the_editor_is_over_the_field_for_the_page()
    {
        _web.Load(
            "<style>#c { width: 200px; padding: 20px } #t { width: 150px; height: 40px } #c:hover { margin-left: 7px }</style>"
                + "<div id=c><textarea id=t></textarea></div><script>const log = []; const c = document.querySelector('#c');"
                + "for (const t of ['mouseenter', 'mouseleave', 'mousedown', 'mouseup', 'click']) c.addEventListener(t, () => { log.push(t); document.title = log.join(' '); });</script>"
        );
        Focus("#t");
        (int x, int y) = _web.Centre("#t");

        _router.HandleMouseMove(15, y);
        _web.Settle();
        _router.HandleMouseMove(x, y);
        _web.Settle();
        Assert.Same(Editor, _router.HoveredControl);
        Assert.Equal(7, _web.View.BoxOf("#c")!.Value.X);

        Editor!.HostPointer!(new HostPointerInput(HostPointerKind.Down, X: 5, Y: 5));
        Editor!.HostPointer!(new HostPointerInput(HostPointerKind.Up, X: 5, Y: 5));
        Assert.Equal("mouseenter mousedown mouseup click", _web.View.Title);

        _router.HandleMouseMove(10, 310);
        _web.Settle();
        Assert.Equal("mouseenter mousedown mouseup click mouseleave", _web.View.Title);
        Assert.Equal(0, _web.View.BoxOf("#c")!.Value.X);
    }

    // Windows' EDIT is still handling the key when its change is told: it goes once that is done.
    [Fact]
    public void An_editor_an_input_handler_closes_is_disposed_of_after_its_change()
    {
        _web.Load("<input id=t><script>const t = document.querySelector('#t'); t.oninput = () => t.remove();</script>");
        Focus("#t");
        TextBox editor = Editor!;
        bool? disposed = null;
        editor.TextChanged += _ => disposed = editor.IsDisposed;

        editor.SimulateTypedTextForTest("x");

        Assert.False(disposed);
        Assert.Null(Editor);
        _web.Settle();
        Assert.True(editor.IsDisposed);
        Assert.Same(_web.View, _router.FocusedControl);
    }
}
