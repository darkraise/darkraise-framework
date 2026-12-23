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
            foreach (string key in new[] { "End", "ArrowLeft", "ArrowLeft" })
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

    // Chrome 150: the caret of a value from the markup is at its start, and a script's value takes it to the end.
    [Fact]
    public void Tab_selects_a_line_of_text_and_goes_back_to_a_text_areas_caret()
    {
        (WebPage page, _) = Open(
            Base + "<input id=t value=hello><textarea id=a>two\nlines</textarea><input id=r readonly value=ro>"
        );
        using (page)
        {
            (int, int) Selected() => (page.FocusedField!.SelectionStart, page.FocusedField.SelectionEnd);
            Key(page, "Tab");
            Assert.Equal((0, 5), Selected());
            Key(page, "Tab");
            Assert.Equal((0, 0), Selected());
            Key(page, "ArrowRight");
            Key(page, "Tab");
            Assert.Equal((0, 2), Selected());
            page.DispatchKey(new WebKeyEvent("Tab", WebModifiers.Shift));
            Assert.Equal((1, 1), Selected());
        }
    }

    [Fact]
    public void A_click_places_a_fields_caret_at_the_nearest_character()
    {
        (WebPage page, _) = Open(
            Base
                + "<input id=t value='a\U0001F600cd' style='padding: 0; border: 0; font: inherit'>"
                + "<textarea id=a rows=4 style='padding: 0; border: 0; font: inherit'>one\n\nthree</textarea>"
        );
        using (page)
        {
            void Caret(string selector, float x, float y, int expected)
            {
                (float X, float Y) box = (Box(page, selector).X, Box(page, selector).Y);
                Click(page, (box.X + x, box.Y + y));
                page.Update();
                Assert.Equal((expected, expected), (page.FocusedField!.SelectionStart, page.FocusedField.SelectionEnd));
            }
            float width = page.Frame!.Items.OfType<TextRunItem>().First(run => run.Element == Element(page, "#t")).Advances[0];
            Caret("#t", 1, 5, 0);
            Caret("#t", width * 0.7f, 5, 1);
            Caret("#t", 100, 5, 5);
            Caret("#a", width * 1.9f, 5, 2);
            Caret("#a", 60, 25, 4);
            Caret("#a", 1, 45, 5);
            Caret("#a", 150, 75, 10);
        }
    }

    // The same selection set again is one the page asked for: the press leaves it.
    [Theory]
    [InlineData("this.select()", 0, 2)]
    [InlineData("this.setSelectionRange(0, 2)", 0, 2)]
    [InlineData("", 2, 2)]
    public void A_press_leaves_the_selection_a_focus_listener_sets(string listener, int start, int end)
    {
        (WebPage page, _) = Open(Base + $"<input id=t value=ab onfocus=\"{listener}\"><button id=b>b</button>");
        using (page)
        {
            for (int i = 0; i < 2; i++)
            {
                (float X, float Y) box = (Box(page, "#t").X, Box(page, "#t").Y);
                Click(page, (box.X + 100, box.Y + 5));
                page.Update();
                Assert.Equal((start, end), (page.FieldOf("#t")!.SelectionStart, page.FieldOf("#t")!.SelectionEnd));
                Click(page, "#b");
                page.Update();
            }
        }
    }

    [Theory]
    [InlineData("center", 0.5f)]
    [InlineData("right", 1)]
    [InlineData("left", 0)]
    public void A_fields_text_and_caret_follow_its_text_align(string align, float share)
    {
        (WebPage page, _) = Open(
            Base
                + $"<style>input, textarea {{ display: block; padding: 0; border: 0; font: inherit; width: 200px; text-align: {align} }}</style>"
                + "<input id=t value=abcd><textarea id=a rows=3>ab\nabcd</textarea><input id=p placeholder=abcd>"
        );
        using (page)
        {
            TextRunItem[] runs = [.. page.Frame!.Items.OfType<TextRunItem>()];
            Assert.Equal(["abcd", "ab", "abcd", "abcd"], runs.Select(run => run.Text));
            Assert.All(runs, run => Assert.Equal((200 - run.Advances.Sum()) * share, run.X, 0.01f));

            (float X, float Y) box = (Box(page, "#t").X, Box(page, "#t").Y);
            Click(page, (runs[0].X + runs[0].Advances[0] * 1.1f, box.Y + 5));
            Assert.Equal(1, page.FieldOf("#t")!.SelectionStart);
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
    public void Tab_onto_a_text_field_opens_the_editor_with_its_text_selected_and_tab_away_closes_it()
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
            Assert.Equal((0, 5), (page.FocusedField!.SelectionStart, page.FocusedField.SelectionEnd));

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

    // HTML's focus fixup, before the next key and with the next frame.
    [Theory]
    [InlineData("b.disabled = true")]
    [InlineData("b.hidden = true")]
    [InlineData("p.style.display = 'none'")]
    [InlineData("b.style.visibility = 'hidden'")]
    [InlineData("p.setAttribute('inert', '')")]
    public void An_element_that_cannot_have_the_focus_any_more_loses_it(string change)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=p><button id=b>send</button></div>",
            "var log = []; b.onclick = () => { log.push('sent'); "
                + change
                + "; };"
                + " for (const t of ['blur', 'focusout', 'keydown']) document.addEventListener(t, e => log.push(t + ' ' + e.target.id), true);"
        );
        Click(page.View, "#b");
        Key(page.View, "Enter");
        Key(page.View, " ");
        Assert.Equal("sent,blur b,focusout b,keydown ,keydown ", page.Eval("log"));

        page.Eval(
            "(p.style = b.style = '', b.disabled = b.hidden = false, p.removeAttribute('inert'), b.focus(), b.onclick(), log = [])"
        );
        page.View.Update();
        Assert.Equal("blur b,focusout b|BODY", page.Eval("log + '|' + document.activeElement.nodeName"));
    }

    [Fact]
    public void Text_typed_after_its_field_was_hidden_goes_nowhere()
    {
        using Scripted.Page page = Scripted.Open("<div id=p><input id=i></div>");
        Click(page.View, "#i");
        Assert.True(page.View.DispatchTextInput("ab"));
        page.Eval("p.style.display = 'none'");
        Assert.False(page.View.DispatchTextInput("cd"));
        Assert.Equal("ab", page.Eval("i.value"));
    }

    // Tab goes on from the text clicked, or from where the element that had the focus stood, as in Chrome.
    [Theory]
    [InlineData("#text", "", "b", "a")]
    [InlineData("#c", "c.remove()", "d", "b")]
    [InlineData("#c", "c.disabled = true", "d", "b")]
    [InlineData("#c", "c.blur()", "d", "b")]
    [InlineData("#c", "list.innerHTML = '<button id=n1>1</button><button id=n2>2</button>'", "n1", "b")]
    [InlineData("#a", "location.hash = 'list'", "c", "b")]
    [InlineData("#text", "text.parentNode.innerHTML = '<p><button id=n>n</button></p>'", "n", "a")]
    public void Tab_goes_on_from_where_the_user_was(string clicked, string change, string next, string previous)
    {
        foreach ((WebModifiers held, string expected) in new[] { (WebModifiers.None, next), (WebModifiers.Shift, previous) })
        {
            using Scripted.Page page = Scripted.Open(
                "<button id=a>a</button><div><p><span id=text>text</span></p></div><button id=b>b</button><div id=list><button id=c>c</button></div><button id=d>d</button>"
            );
            Click(page.View, clicked);
            page.Eval($"(() => {{ {change} }})()");
            page.View.Update();
            Assert.True(Key(page.View, "Tab", held));
            Assert.Equal(expected, page.View.FocusedElement!.Id);
        }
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

    // One element takes the focus by autofocus, and none while another has it.
    [Theory]
    [InlineData("", "[]", "q2")]
    [InlineData("", "(a.focus(), a.blur())", "q2")]
    [InlineData("", "a.focus()", "a")]
    [InlineData("autofocus", "a.blur()", "")]
    public void Autofocus_of_an_element_a_script_inserts_takes_the_focus(string first, string before, string expected)
    {
        using Scripted.Page page = Scripted.Open($"<input id=a {first}><div id=h></div>");
        page.Eval(
            $"({before}, h.innerHTML = '<input id=q1><input disabled autofocus><input id=q2 autofocus><input id=q3 autofocus>')"
        );
        page.View.Update();
        Assert.Equal(expected, page.View.FocusedElement?.Id ?? "");
        page.Eval("(document.activeElement.blur(), h.innerHTML = '<input autofocus>')");
        page.View.Update();
        Assert.True(expected == "a" || page.View.FocusedElement is null);
    }
}
