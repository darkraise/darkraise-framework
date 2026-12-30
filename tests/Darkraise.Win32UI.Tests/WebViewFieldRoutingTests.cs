using Darkraise.Layout.Painting;
using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Which keys and fields go to the page and which to its field editor (plan D14), with a recorder in the editor's place and
// key messages sent to a window that has no handle.
[Collection("ThemeManager")]
public sealed class WebViewFieldRoutingTests : IDisposable
{
    private const int VkBack = 0x08;
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkA = 0x41;
    private const int VkSlash = 0xBF;

    private const string Log =
        "<script>const log = []; const say = s => { log.push(s); document.title = log.join(', '); };"
        + "for (const t of ['keydown', 'keyup']) addEventListener(t, e => say([t, e.key, e.code, e.repeat].join(' ')), true);"
        + "for (const t of ['input', 'change', 'submit']) addEventListener(t, e => { say(t + ' ' + e.target.id); if (t === 'submit') e.preventDefault(); }, true);</script>";

    private readonly WebViewHarness _web = new();
    private readonly RecordingEditor _editor = new();
    private readonly Window _window = new();
    private readonly InputRouter _router;

    public WebViewFieldRoutingTests()
    {
        ThemeManager.Initialize();
        _window.Add(_web.View);
        _web.View.IsVisualNode = true;
        _router = new InputRouter(_window);
        _window.SetInputRouterForTest(_router);
        _web.View.FieldEditor = _editor;
        _router.SetFocus(_web.View);
    }

    public void Dispose() => _web.Dispose();

    private void Focus(string selector)
    {
        Assert.True(_web.View.FocusElement(selector));
        _web.Settle();
    }

    // A key message to the window: down, its queued character unless the window drops it, up.
    private bool Stroke(int key, int scanCode, char character)
    {
        nint flags = (scanCode << 16) | 1;
        _window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, key, flags);
        bool dropped = _window.SwallowChar();
        if (!dropped)
            _router.HandleChar(character);
        _window.HandleMessageForTest(NativeConstants.WM_KEYUP, key, unchecked(flags | (nint)0xC0000000));
        _web.Settle();
        return !dropped;
    }

    [Fact]
    public void The_editor_opens_over_the_focused_field_follows_it_and_closes_with_the_focus()
    {
        _web.Load("<input id=one><textarea id=two></textarea><button id=b>b</button>");
        Focus("#one");
        Rectangle content = _web.View.ToControl(_editor.Placement!.Bounds);
        Rectangle box = _web.View.BoxOf("#one")!.Value;
        Assert.True(content.X > box.X && content.Right < box.Right, $"{content} in {box}");
        Assert.False(_editor.Placement.IsMultiLine);

        Assert.True(_web.View.EditorKeyDown(VkTab));
        _web.Settle();
        Assert.True(_editor.Placement.IsMultiLine);
        Assert.True(_web.View.EditorKeyDown(VkTab));
        _web.Settle();

        Assert.Equal(["open one", "close one", "open two", "close two"], _editor.Calls);
        Assert.Equal("b", _web.Page.FocusedElement!.Id);
        Assert.Empty(_web.FocusLeft);
    }

    [Theory]
    [InlineData("<input id=t><div style='height: 3000px'></div>", "scroll")]
    [InlineData("<input id=t><div id=c hidden style='position: fixed; inset: 0; background: red'></div>", "cover")]
    [InlineData("<input id=t><div id=c></div>", "blur")]
    public void A_field_that_scrolls_away_is_covered_or_blurs_loses_its_editor(string body, string how)
    {
        _web.Load(
            body
                + "<script>const by = { cover: () => c.hidden = false, blur: () => t.blur(), scroll: () => {} };"
                + "const c = document.querySelector('#c'), t = document.querySelector('#t'); onkeyup = () => by[document.title]();</script>"
                + $"<title>{how}</title>"
        );
        Focus("#t");

        if (how == "scroll")
            _web.View.ScrollBy(0, 100);
        _web.View.ReleaseKey(VkA);
        _web.Settle();

        Assert.Equal(["open t", how == "blur" ? "close t" : "hide t"], _editor.Calls);
    }

    [Fact]
    public void What_the_editor_types_is_the_fields_and_what_a_script_sets_comes_back()
    {
        _web.Load(
            "<input id=t value=ab><script>t = document.querySelector('#t'); t.oninput = () => t.value = t.value.toUpperCase();</script>"
        );
        Focus("#t");

        _web.Page.SetFieldValue(_editor.Field!, "abc", caret: 3);
        _web.Settle();

        Assert.Equal("ABC", _editor.Field!.Value);
        Assert.Equal(["open t", "open t"], _editor.Calls);
    }

    // The editor keeps what edits its text; a line's Enter, a dialog's Escape and zoom are the page's and the view's.
    [Fact]
    public void The_editor_is_left_the_keys_that_edit()
    {
        _web.Load("<form><input id=t value=x></form><textarea id=a></textarea>" + Log);
        Focus("#t");
        Assert.False(_web.View.EditorKeyDown(VkA));
        Assert.False(_web.View.EditorKeyDown(VkEscape));
        _web.Page.SetFieldValue(_editor.Field!, "xy", caret: 2);
        Assert.True(_web.View.EditorKeyDown(VkReturn));
        Focus("#a");
        Assert.False(_web.View.EditorKeyDown(VkReturn));
        _web.Held = WebModifiers.Control;
        Assert.False(_web.View.EditorKeyDown('C'));
        Assert.True(_web.View.EditorKeyDown(0xBB));

        Assert.Equal(1.1, _web.View.Zoom, 6);
        Assert.Empty(_web.Copied);
        Assert.Contains("input t, keydown Enter Enter false, change t, submit ", _web.View.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void A_key_a_script_refuses_never_reaches_the_editor_nor_does_its_character()
    {
        _web.Load("<input id=t><script>onkeydown = e => { if (e.key === 'a') e.preventDefault(); };</script>");
        Focus("#t");

        Assert.True(_web.View.EditorKeyDown(VkA));
        Assert.True(_window.SwallowChar());
        Assert.False(_web.View.EditorKeyDown('B'));
        Assert.False(_window.SwallowChar());
    }

    [Theory]
    [InlineData(VkReturn)]
    [InlineData(VkSpace)]
    [InlineData(VirtualKeys.AltDown)]
    public void A_select_shows_its_options_unless_a_script_refuses(int key)
    {
        const string Select = "<select id=s><option>a<option>b</select>";
        _web.Load(Select);
        Focus("#s");
        _web.Key(key);
        Assert.Equal(["options s"], _editor.Calls);

        _web.Load(Select + "<script>onkeydown = e => e.preventDefault();</script>");
        Focus("#s");
        _web.Key(key);
        Assert.Equal(["options s"], _editor.Calls);
    }

    [Fact]
    public void A_key_message_tells_the_page_the_physical_key_and_its_repeats()
    {
        _web.Load("<p>text</p>" + Log);

        _window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, VkReturn, 0x11C0001);
        _window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, VkReturn, 0x411C0001);
        _window.HandleMessageForTest(NativeConstants.WM_KEYUP, VkReturn, unchecked((nint)0xC11C0001));

        Assert.Equal(
            "keydown Enter NumpadEnter false, keydown Enter NumpadEnter true, keyup Enter NumpadEnter false",
            _web.View.Title
        );
    }

    // "/" to reach a search field: refused, as pages do, it is not typed there; not refused it is, as in a browser.
    [Theory]
    [InlineData("e.preventDefault();", false)]
    [InlineData("", true)]
    public void A_shortcut_that_moves_the_focus_to_a_field_is_typed_there_only_when_not_refused(string refuse, bool typed)
    {
        _web.View.UsesLiveEditor = false;
        _web.Load(
            $"<input id=q><script>onkeydown = e => {{ if (e.key === '/') {{ {refuse} document.querySelector('#q').focus(); }} }};</script>"
        );

        Assert.Equal(typed, Stroke(VkSlash, 0x35, '/'));
        Assert.Equal(typed ? "/" : "", _web.Page.FocusedField!.Value);

        Assert.True(Stroke(VkA, 0x1E, 'a'));
        Assert.Equal(typed ? "/a" : "a", _web.Page.FocusedField.Value);
    }

    [Fact]
    public void Without_a_live_editor_the_page_takes_what_is_typed()
    {
        _web.View.UsesLiveEditor = false;
        _web.Load("<input id=t>" + Log);
        Focus("#t");

        Stroke(VkA, 0x1E, 'a');

        Assert.Empty(_editor.Calls);
        Assert.Equal("a", _web.Page.FocusedField!.Value);
        Assert.Equal("keydown a KeyA false, input t, keyup a KeyA false", _web.View.Title);
    }

    // The real editor: what it leaves (Escape, Ctrl+Enter, Ctrl+Tab) comes up the tree to the view, which gave it to the
    // page already.
    [Theory]
    [InlineData(VkEscape)]
    [InlineData(VkReturn)]
    [InlineData(VkTab)]
    public void The_page_hears_a_key_of_the_live_editor_once(int key)
    {
        _web.View.FieldEditor = new WebFieldEditor(_web.View);
        _web.Load("<textarea id=t></textarea>" + Log);
        Focus("#t");
        TextBox editor = _web.View.Children.OfType<TextBox>().Single();
        Assert.Same(editor, _router.FocusedControl);
        _web.Held = WebModifiers.Control;

        Assert.False(editor.OfferKeyToHost(key));
        Assert.False(InputRouter.BubbleKeyDown(editor, key));
        editor.HostKeyUp!(key);

        Assert.Equal(2, _web.View.Title.Split(", ").Length);
    }

    // A script may take the field away while the editor handles the key.
    [Fact]
    public void A_live_editor_closed_by_its_own_key_acts_on_it_no_more()
    {
        _web.View.FieldEditor = new WebFieldEditor(_web.View);
        _web.Load("<input id=t><script>onkeydown = () => document.querySelector('#t').remove();</script>");
        Focus("#t");
        TextBox editor = _web.View.Children.OfType<TextBox>().Single();

        Assert.True(editor.OfferKeyToHost(VkA));

        Assert.True(editor.IsDisposed);
        Assert.Same(_web.View, _router.FocusedControl);
    }

    // The window got the key while no editor was open: the one it opens is given it as Windows sent it, and offers it to its
    // host first, as it does each key.
    [Fact]
    public void The_key_that_opens_the_live_editor_is_given_to_it_once()
    {
        const int Flags = 0x0E0001;
        var given = new List<(int Key, IntPtr Flags)>();
        _web.View.FieldEditor = new WebFieldEditor(_web.View);
        _web.View.SendKeyToEditor = (editor, key, flags) =>
        {
            Assert.Same(editor, _router.FocusedControl);
            Assert.False(editor.OfferKeyToHost(key));
            given.Add((key, flags));
        };
        _web.Load("<input id=t value=ab><div style='height: 3000px'></div>" + Log);
        _web.Wheel((10, 200), -1200);
        _web.Page.Dom!.Engine.Evaluate("document.querySelector('#t').focus({ preventScroll: true })");
        _web.Settle();
        _router.SetFocus(_web.View);
        Assert.Empty(_web.View.Children.OfType<TextBox>());

        _window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, VkBack, Flags);

        Assert.Single(_web.View.Children.OfType<TextBox>());
        Assert.Equal((VkBack, (IntPtr)Flags), Assert.Single(given));
        Assert.Equal("keydown Backspace Backspace false", _web.View.Title);

        // An open editor gets its keys from the window.
        _window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, VkBack, Flags);
        Assert.Single(given);
    }

    // The innermost box that can move takes the wheel (UX-1): the field's text, then the page.
    [Fact]
    public void The_wheel_scrolls_the_edited_text_before_the_page()
    {
        _web.Load("<textarea id=t></textarea><div style='height: 3000px'></div>");
        Focus("#t");
        _editor.Lines = 1;

        Assert.True(_web.Wheel(_web.Centre("#t"), -120));
        Assert.Equal(0, _web.View.Frame!.ScrollY);
        Assert.True(_web.Wheel(_web.Centre("#t"), -120));

        Assert.Equal(48, _web.View.Frame!.ScrollY);
        Assert.Equal(["open t", "scroll t 48", "scroll t 48", "hide t"], _editor.Calls);
    }

    private sealed class RecordingEditor : IFieldEditorHost
    {
        internal List<string> Calls { get; } = [];

        internal FormFieldState? Field { get; private set; }

        internal FieldEditorPlacement? Placement { get; private set; }

        public void OpenEditor(FormFieldState field, FieldEditorPlacement placement)
        {
            Calls.Add((placement.IsHidden ? "hide " : "open ") + field.Element.Id);
            (Field, Placement) = (field, placement);
        }

        public void CloseEditor(FormFieldState field) => Calls.Add("close " + field.Element.Id);

        // How often the text can still scroll.
        internal int Lines { get; set; }

        public bool ScrollEditor(FormFieldState field, float deltaX, float deltaY)
        {
            Calls.Add($"scroll {field.Element.Id} {deltaY}");
            return Lines-- > 0;
        }

        public void OpenOptions(FormFieldState field, DisplayRect bounds) => Calls.Add("options " + field.Element.Id);
    }
}
