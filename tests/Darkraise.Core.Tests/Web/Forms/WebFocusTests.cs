using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// UX-3: Tab order, :focus-visible and scrolling into view; D14: the host's editor over the focused text field only.
[Trait("Category", "Webview")]
public sealed class WebFocusTests
{
    private const string Base = "<style>body { margin: 0; font: 16px/20px sans-serif }</style>";

    [Fact]
    public void Tab_moves_through_focusable_elements_in_order_and_past_the_last_leaves_the_page()
    {
        (WebPage page, _) = Open(
            Base
                + "<a id=link href='#x'>l</a><button id=button>b</button><input id=text><input type=checkbox id=check>"
                + "<input type=radio name=g id=r1><input type=radio name=g id=r2 checked><select id=select><option>a</select>"
                + "<textarea id=area></textarea><details><summary id=summary>s</summary><input id=inside></details>"
                + "<div id=zero tabindex=0>d</div><span id=minus tabindex=-1>n</span><input id=off disabled>"
                + "<input type=hidden id=hidden><input id=none style='display: none'><div id=first tabindex=2>f</div>"
                + "<a id=plain>no href</a>"
        );
        using (page)
        {
            var order = new List<string>();
            while (Key(page, "Tab"))
                order.Add(page.FocusedElement!.Id);
            Assert.Equal(["first", "link", "button", "text", "check", "r2", "select", "area", "summary", "zero"], order);
            Assert.Null(page.FocusedElement);

            Assert.True(Key(page, "Tab", WebModifiers.Shift));
            Assert.Equal("zero", page.FocusedElement!.Id);
            Key(page, "Tab", WebModifiers.Shift);
            Assert.Equal("summary", page.FocusedElement!.Id);
        }
    }

    [Theory]
    [InlineData("#middle", WebModifiers.None, "c")]
    [InlineData("#middle", WebModifiers.Shift, "b")]
    [InlineData("#panel", WebModifiers.None, "inside")]
    [InlineData("#last", WebModifiers.None, null)]
    [InlineData("#first", WebModifiers.Shift, null)]
    public void Tab_continues_from_a_clicked_element_that_is_no_stop_itself(string clicked, WebModifiers shift, string? expected)
    {
        (WebPage page, _) = Open(
            Base
                + "<p id=first tabindex=-1>first</p><button id=a>a</button><button id=b>b</button><p id=middle tabindex=-1>middle</p>"
                + "<button id=c>c</button><div id=panel tabindex=-1>panel<p><button id=inside>i</button></div><p id=last tabindex=-1>last</p>"
        );
        using (page)
        {
            Click(page, At(page, clicked[1..], 1));
            Assert.Equal(clicked[1..], page.FocusedElement!.Id);

            Assert.Equal(expected is not null, Key(page, "Tab", shift));

            Assert.Equal(expected, page.FocusedElement?.Id);
        }
    }

    // A character comes as text of its own: a host that is told its key was used would drop it.
    [Theory]
    [InlineData("a", false)]
    [InlineData(" ", false)]
    [InlineData("\U0001F600", false)]
    [InlineData("Backspace", true)]
    [InlineData("ArrowUp", true)]
    public void A_key_that_types_into_a_text_field_is_not_used_by_the_page(string key, bool used)
    {
        (WebPage page, _) = Open(Base + "<input id=t><div style='height: 3000px'></div>");
        using (page)
        {
            Key(page, "Tab");
            Assert.Equal(used, Key(page, key));
            page.Update();
            Assert.Equal(0, page.Frame!.ScrollY);
        }
    }

    [Fact]
    public void The_caret_and_deleting_step_over_a_character_of_two_units()
    {
        (WebPage page, _) = Open(Base + "<input id=t value='a\U0001F600\U0001F601b'>");
        using (page)
        {
            Key(page, "Tab");
            FormFieldState field = page.FocusedField!;
            foreach (string key in new[] { "ArrowLeft", "ArrowLeft" })
                Key(page, key);
            Assert.Equal((3, 3), (field.SelectionStart, field.SelectionEnd));
            Key(page, "Backspace");
            Assert.Equal("a\U0001F601b", field.Value);
            Key(page, "ArrowRight");
            Assert.Equal((3, 3), (field.SelectionStart, field.SelectionEnd));
            Key(page, "ArrowLeft");
            Key(page, "Delete");
            Assert.Equal("ab", field.Value);
        }
    }

    // A browser's tabs, or a tab control around the page, change with it.
    [Fact]
    public void Ctrl_Tab_is_left_to_the_host()
    {
        (WebPage page, _) = Open(Base + "<button id=a>a</button><button id=b>b</button>");
        using (page)
        {
            Key(page, "Tab");
            Assert.False(Key(page, "Tab", WebModifiers.Control));
            Assert.False(Key(page, "Tab", WebModifiers.Control | WebModifiers.Shift));
            Assert.Equal("a", page.FocusedElement!.Id);
        }
    }

    [Fact]
    public void Keyboard_focus_is_visible_and_a_click_on_a_button_is_not()
    {
        (WebPage page, _) = Open(Base + "<button id=b>Button</button><input id=t>");
        using (page)
        {
            Key(page, "Tab");
            page.Update();
            Assert.NotEqual("none", Computed(page, "#b", "outline-style"));

            Click(page, "#b");
            page.Update();
            Assert.Equal("none", Computed(page, "#b", "outline-style"));

            // A text field shows its ring whatever focused it, as Chrome does.
            Click(page, "#t");
            page.Update();
            Assert.NotEqual("none", Computed(page, "#t", "outline-style"));
        }
    }

    [Fact]
    public void A_click_outside_anything_focusable_blurs()
    {
        (WebPage page, _) = Open(Base + "<button id=b>Button</button><p id=p>text</p>");
        using (page)
        {
            Click(page, "#b");
            Assert.Equal("b", page.FocusedElement!.Id);
            Click(page, At(page, "text", 1));
            Assert.Null(page.FocusedElement);
        }
    }

    [Fact]
    public void Focus_scrolls_the_element_into_view()
    {
        (WebPage page, _) = Open(Base + "<div style='height: 3000px'></div><input id=t><div style='height: 3000px'></div>");
        using (page)
        {
            Key(page, "Tab");
            page.Update();
            float top = Box(page, "#t").Y;
            Assert.InRange(top, 0, 600 - Box(page, "#t").Height);
            Assert.True(page.Frame!.ScrollY > 0);
        }
    }

    [Fact]
    public void Tab_onto_a_text_field_opens_the_editor_with_the_caret_at_the_end_and_tab_away_closes_it()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(
            Base
                + "<input id=t value=hello style='font-size: 20px; line-height: 30px'><button id=b>b</button><textarea id=a></textarea>",
            Options(editor)
        );
        using (page)
        {
            Key(page, "Tab");
            Assert.Empty(editor.Calls);
            page.Update();
            Assert.Equal(["open t"], editor.Calls);
            FieldEditorPlacement placement = editor.Placement!;
            FormFieldItem item = page.Frame!.Items.OfType<FormFieldItem>().First(i => i.Element!.Id == "t");
            Assert.Equal(item.Bounds, placement.Bounds);
            Assert.Equal((20, 30), (placement.Font.Size, placement.LineHeight));
            Assert.False(placement.IsMultiLine);
            Assert.Equal((5, 5), (page.FocusedField!.SelectionStart, page.FocusedField.SelectionEnd));

            Key(page, "Tab");
            page.Update();
            Assert.Equal(["open t", "close t"], editor.Calls);

            Click(page, "#a");
            page.Update();
            Assert.Equal(["open t", "close t", "open a"], editor.Calls);
            Assert.True(editor.Placement!.IsMultiLine);
        }
    }

    [Fact]
    public void The_editor_closes_when_a_scroll_moves_its_field_and_does_not_reopen_by_itself()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + "<input id=t><div style='height: 3000px'></div>", Options(editor));
        using (page)
        {
            Click(page, "#t");
            page.Update();
            page.ScrollBy(0, 10);
            page.Update();
            page.Update();
            Assert.Equal(["open t", "close t"], editor.Calls);

            // A click on the field opens it again.
            Click(page, "#t");
            page.Update();
            Assert.Equal(["open t", "close t", "open t"], editor.Calls);
        }
    }

    [Fact]
    public void The_editor_closes_when_something_covers_its_field()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(
            Base
                + "<style>#cover { position: fixed; top: 0; left: 0; width: 800px; height: 100px; display: none }"
                + " .covered #cover { display: block }</style><div id=cover></div><input id=t>",
            Options(editor)
        );
        using (page)
        {
            Click(page, "#t");
            page.Update();
            page.Document!.Body!.SetAttribute("class", "covered");
            page.Update();
            Assert.Equal(["open t", "close t"], editor.Calls);
        }
    }

    [Fact]
    public void The_editor_is_told_that_a_field_is_a_password()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + "<input id=t><input id=p type=password>", Options(editor));
        using (page)
        {
            Click(page, "#t");
            page.Update();
            Assert.False(editor.Placement!.IsPassword);
            Click(page, "#p");
            page.Update();
            Assert.True(editor.Placement!.IsPassword);
        }
    }

    // The page keeps the keys that leave the field; the rest are the editor's, and scroll nothing.
    [Fact]
    public void Keys_from_the_editor_are_the_editor_s_but_for_tab_enter_and_escape()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(
            Base + "<input id=t value=text><button id=b>b</button><div style='height: 3000px'></div>",
            Options(editor)
        );
        using (page)
        {
            List<string> events = RecordEvents(page);
            Click(page, "#t");
            page.Update();
            FormFieldState field = page.FocusedField!;
            foreach (string key in new[] { "Backspace", "ArrowLeft", "Home", "PageDown", " ", "x", "ArrowDown", "Escape" })
                Assert.False(Key(page, key), key);
            Assert.False(Key(page, "a", WebModifiers.Control));
            page.Update();
            Assert.Equal(("text", 4, 0f), (field.Value, field.SelectionEnd, page.Frame!.ScrollY));

            page.SetFieldValue(field, "te-xt", caret: 3);
            Assert.Equal((3, 3), (field.SelectionStart, field.SelectionEnd));
            Assert.True(Key(page, "Enter"));
            Assert.Equal(["input t", "change t"], events);
            Assert.True(Key(page, "Tab"));
            page.Update();
            Assert.Equal(("b", "open t, close t"), (page.FocusedElement!.Id, string.Join(", ", editor.Calls)));
        }
    }

    // A text area that grows with its text, and a script that rewrites it, keep the editor open.
    [Fact]
    public void The_editor_follows_its_field_through_a_layout_and_a_script_s_change()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(
            Base
                + "<textarea id=t style='height: 40px'></textarea><script>const t = document.querySelector('textarea');"
                + "t.oninput = () => { t.style.height = 40 + 10 * t.value.length + 'px'; };</script>",
            Options(editor)
        );
        using (page)
        {
            Click(page, "#t");
            page.Update();
            float before = editor.Placement!.Bounds.Height;

            page.SetFieldValue(page.FocusedField!, "ab", caret: 1);
            page.Update();
            page.Update();
            Assert.Equal(["open t", "open t"], editor.Calls);
            Assert.Equal((before + 20, 1), (editor.Placement!.Bounds.Height, page.FocusedField!.SelectionStart));

            page.Dom!.Engine.Evaluate("t.value = 'rewritten'");
            page.Update();
            page.Update();
            Assert.Equal(["open t", "open t", "open t"], editor.Calls);
            page.SetFieldValue(page.FocusedField!, "from the host");
            page.Update();
            Assert.DoesNotContain("close t", editor.Calls);
            Assert.Equal("from the host", page.FieldOf("textarea")!.Value);
            Assert.Null(page.FieldOf("script"));
        }
    }

    [Fact]
    public void No_editor_opens_for_a_field_that_is_not_text()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + "<input type=checkbox id=c><select id=s><option>a</select>", Options(editor));
        using (page)
        {
            Key(page, "Tab");
            page.Update();
            Key(page, "Tab");
            page.Update();
            Assert.Empty(editor.Calls);
        }
    }

    // A change listener that renders its rows anew takes the edited field away, and the focus still goes where it was going.
    [Fact]
    public void A_change_that_renders_the_edited_field_anew_keeps_the_focus_moving()
    {
        (WebPage page, _) = Open(
            Base
                + "<div id=l><input id=a></div><input id=add><script>const l = document.getElementById('l');"
                + "l.onchange = () => { l.innerHTML = '<input id=a>'; };</script>"
        );
        using (page)
        {
            Click(page, "#a");
            page.DispatchTextInput("x");
            Click(page, "#add");
            Assert.Equal("add", page.FocusedElement!.Id);
            page.DispatchTextInput("new");
            Assert.Equal("new", page.FocusedField!.Value);
        }
    }

    [Fact]
    public void Focus_scrolls_the_scroll_containers_around_the_element()
    {
        (WebPage page, _) = Open(
            Base
                + "<div id=c style='height: 100px; overflow: auto'><button id=k1>1</button><div style='height: 900px'></div>"
                + "<button id=k2 style='height: 20px'>2</button></div>"
        );
        using (page)
        {
            Key(page, "Tab");
            Key(page, "Tab");
            page.Update();
            Assert.Equal("k2", page.FocusedElement!.Id);
            Assert.InRange(Box(page, "#k2").Y, 0, 80);
            Assert.Equal(0, page.Frame!.ScrollY);
        }
    }

    // Chrome leaves the focus alone when the page starts at a fragment or a script gave the focus away.
    [Theory]
    [InlineData("", "", "second")]
    [InlineData("", "p", null)]
    [InlineData("<script>document.getElementById('b').focus()</script>", "", "b")]
    public void Autofocus_takes_the_focus_once_the_page_is_laid_out(string script, string fragment, string? expected)
    {
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(Options(), host);
        page.LoadHtml(
            Base + "<input autofocus disabled><input id=second autofocus><button id=b>b</button><p id=p>text</p>" + script,
            AppContext.BaseDirectory
        );
        host.RunUntilIdle();
        if (fragment.Length > 0)
            page.ScrollToFragment(fragment);
        page.Update();
        Assert.Equal(expected, page.FocusedElement?.Id);
        Key(page, "Escape");
        Click(page, "#p");
        page.Update();
        Assert.Null(page.FocusedElement);
    }

    // Chrome's: out of view goes to the middle, partly in view to the nearer edge; sideways what shows at all stays.
    [Theory]
    [InlineData("top: 500px; height: 20px", 0, 0, 460)]
    [InlineData("top: 90px; height: 20px", 0, 0, 10)]
    [InlineData("top: 90px; height: 20px", 100, 0, 90)]
    [InlineData("top: 40px; height: 20px", 0, 0, 0)]
    [InlineData("top: 50px; height: 300px", 0, 0, 50)]
    [InlineData("top: 50px; height: 300px", 300, 0, 250)]
    [InlineData("top: 50px; height: 300px", 100, 0, 100)]
    [InlineData("left: 195px; width: 40px", 0, 0, 0)]
    [InlineData("left: 200px; width: 40px", 0, 120, 0)]
    [InlineData("left: 300px; width: 400px", 0, 400, 0)]
    public void Focus_scrolls_what_is_out_of_view_to_the_middle(string place, int from, int x, int y)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=s style='position: relative; width: 200px; height: 100px; overflow: hidden'><div style='width: 2000px; height: 2000px'></div>"
                + $"<button id=t style='position: absolute; left: 0; top: 0; width: 40px; height: 20px; padding: 0; border: 0; {place}'></button></div>"
        );
        Assert.Equal($"{x} {y}", page.Eval($"(s.scrollTop = {from}, t.focus(), s.scrollLeft + ' ' + s.scrollTop)"));
    }
}
