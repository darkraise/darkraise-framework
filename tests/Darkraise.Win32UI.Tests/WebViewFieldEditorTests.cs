using Darkraise.Web;
using Darkraise.Win32UI.Controls;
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
    private const int VkTab = 0x09;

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

    // Not a click: a press in a window captures the mouse through user32.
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

    [Fact]
    public void An_editor_closed_by_a_scroll_leaves_the_focus_on_the_view()
    {
        _web.Load("<input id=t><div style='height: 3000px'></div>");
        Focus("#t");

        _web.Wheel((10, 200), -120);

        Assert.Null(Editor);
        Assert.Same(_web.View, _router.FocusedControl);
        _web.View.OnChar('x');
        Assert.Equal("x", _web.Page.FocusedField!.Value);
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
        Assert.Equal(new HostTextStyle("Georgia", 20, 700 << 16, red, 30), Editor!.HostText);
        Assert.Equal(["cd", "ef"], PageTexts());

        _web.View.Zoom = 2;
        Assert.Equal(new HostTextStyle("Georgia", 40, 700 << 16, red, 60), Editor!.HostText);

        // A placeholder is the page's to draw until something is typed.
        Focus("#e");
        Assert.Equal(["ab", "cd", "ef"], PageTexts());
        Editor!.SimulateTypedTextForTest("x");
        Assert.Equal(["ab", "cd"], PageTexts());
    }

    // The page knows the caret only from the last edit: a field that moves would take the user's back to where that was.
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
    public void The_editor_bounds_the_sizes_a_page_asks_for(string style, float size, byte alpha, float line)
    {
        _web.Load($"<input id=i style='{style}' value=ab><textarea id=t style='{style}'>ab</textarea>");
        foreach (string selector in new[] { "#i", "#t" })
        {
            Focus(selector);

            HostTextStyle look = Editor!.HostText!;
            Assert.Equal((size, alpha), (look.Size, look.Color.A));
            Assert.InRange(look.LineHeight, 1, line);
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
