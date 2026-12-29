using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// The host's editor follows its field through scrolls, layouts and zooms, and hides while the field is not wholly in view.
[Trait("Category", "Webview")]
public sealed class WebEditorPlacementTests
{
    private const string Base = "<style>body { margin: 0; font: 16px/20px sans-serif }</style>";
    private const string Tall = "<div style='height: 3000px'></div>";
    private const string Field = "<div style='height: 100px'></div><input id=t style='display: block; height: 20px'>" + Tall;

    private static (WebPage Page, RecordingEditor Editor) Edited(string html, string selector = "#t")
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + html, Options(editor));
        Click(page, selector);
        page.Update();
        Assert.Equal("open t", Taken(editor));
        return (page, editor);
    }

    // What the page asked of the editor since the last look.
    private static string Taken(RecordingEditor editor)
    {
        string calls = string.Join(", ", editor.Calls);
        editor.Calls.Clear();
        return calls;
    }

    private static string Scroll(WebPage page, RecordingEditor editor, float by)
    {
        page.ScrollBy(0, by);
        page.Update();
        page.Update();
        return Taken(editor);
    }

    [Fact]
    public void The_editor_follows_its_field_and_hides_while_a_part_of_it_is_out_of_view()
    {
        (WebPage page, RecordingEditor editor) = Edited(Field);
        using (page)
        {
            float y = editor.Placement!.Bounds.Y;
            Assert.Equal("open t", Scroll(page, editor, 100));
            Assert.Equal(y - 100, editor.Placement!.Bounds.Y);

            Assert.Equal("hide t", Scroll(page, editor, 2));
            Assert.Equal("", Scroll(page, editor, 1000));
            Assert.Equal("t", page.FocusedElement!.Id);

            Assert.Equal("", Scroll(page, editor, -1000));
            Assert.Equal("open t", Scroll(page, editor, -2));
            Assert.Equal(y - 100, editor.Placement!.Bounds.Y);
        }
    }

    [Theory]
    [InlineData("", 81)]
    [InlineData("transform: translate(0, 0)", 81)]
    [InlineData("border-top: 10px solid", 81)]
    public void A_scroll_container_hides_the_editor_of_a_field_it_clips(string style, float over)
    {
        (WebPage page, RecordingEditor editor) = Edited(
            $"<div id=s style='height: 200px; overflow: auto; {style}'><div style='height: 80px'></div>"
                + "<input id=t style='display: block; height: 20px'>"
                + Tall
                + "</div>"
        );
        using (page)
        {
            float top = Box(page, "#s").Y;
            Assert.True(page.DispatchPointer(new WebPointerEvent(WebPointerAction.Wheel, 10, top + 150) { DeltaY = 80 }));
            page.Update();
            Assert.Equal("open t", Taken(editor));

            page.DispatchPointer(new WebPointerEvent(WebPointerAction.Wheel, 10, top + 150) { DeltaY = over - 80 });
            page.Update();
            Assert.Equal("hide t", Taken(editor));
        }
    }

    [Fact]
    public void A_sticky_header_over_the_field_hides_the_editor()
    {
        (WebPage page, RecordingEditor editor) = Edited("<div style='position: sticky; top: 0; height: 40px'>head</div>" + Field);
        using (page)
        {
            Assert.Equal("open t", Scroll(page, editor, 100));
            Assert.Equal("hide t", Scroll(page, editor, 10));
            Assert.Equal("open t", Scroll(page, editor, -10));
        }
    }

    [Fact]
    public void Another_field_that_takes_the_focus_ends_a_hidden_editor()
    {
        (WebPage page, RecordingEditor editor) = Edited(Field + "<button id=b>b</button>");
        using (page)
        {
            Assert.Equal("hide t", Scroll(page, editor, 1000));
            Assert.True(page.FocusElement("#b"));
            page.Update();
            Assert.Equal("close t", Taken(editor));
            Assert.Equal("", Scroll(page, editor, -5000));
        }
    }

    [Fact]
    public void Zoom_resize_and_layout_move_hide_and_show_the_editor()
    {
        (WebPage page, RecordingEditor editor) = Edited(
            "<div id=d style='height: 300px'></div><input id=t style='display: block; height: 20px'>" + Tall
        );
        using (page)
        {
            page.SetViewport(800, 310, 1);
            page.Update();
            Assert.Equal("hide t", Taken(editor));
            page.SetViewport(800, 600, 1);
            page.Update();
            Assert.Equal("open t", Taken(editor));

            page.SetZoom(1.9, 0, 0);
            page.Update();
            Assert.Equal("hide t", Taken(editor));
            page.SetZoom(1, 0, 0);
            page.Update();
            Assert.Equal("open t", Taken(editor));

            Element(page, "#d").SetAttribute("style", "height: 400px");
            page.Update();
            Assert.Equal("open t", Taken(editor));
            Element(page, "#d").SetAttribute("style", "height: 585px");
            page.Update();
            Assert.Equal("hide t", Taken(editor));
            Element(page, "#d").SetAttribute("style", "height: 100px");
            page.Update();
            Assert.Equal("open t", Taken(editor));
        }
    }

    // A text area longer than the viewport is never wholly in view: it has its editor where the user goes to it, until it
    // moves, and again at the next edit.
    [Fact]
    public void A_field_longer_than_the_viewport_has_its_editor_where_the_user_edits_it()
    {
        (WebPage page, RecordingEditor editor) = Edited(
            "<textarea id=t style='display: block; height: 1700px'></textarea>" + Tall
        );
        using (page)
        {
            Element(page, "#t").SetAttribute("style", "display: block; height: 1720px");
            page.Update();
            Assert.Equal("open t", Taken(editor));

            Assert.Equal("hide t", Scroll(page, editor, 50));
            Assert.False(Key(page, "a", code: 'A'));
            page.Update();
            Assert.Equal("open t", Taken(editor));
        }
    }

    [Fact]
    public void A_field_that_grows_out_of_view_as_the_user_types_keeps_its_editor()
    {
        (WebPage page, RecordingEditor editor) = Edited(
            "<div style='height: 500px'></div><textarea id=t style='display: block; height: 60px'></textarea>" + Tall
        );
        using (page)
        {
            page.SetFieldValue(page.FocusedField!, "a", 1);
            Element(page, "#t").SetAttribute("style", "display: block; height: 120px");
            page.Update();
            Assert.Equal("open t", Taken(editor));
        }
    }

    // As Chrome 150: composed and inserted text brings the field into view, what an undo takes back does not.
    [Theory]
    [InlineData("edit", true)]
    [InlineData("compose", true)]
    [InlineData("text", true)]
    [InlineData("undo", false)]
    [InlineData("edit after undo", true)]
    public void Text_that_reaches_a_hidden_editor_brings_its_field_into_view(string how, bool shows)
    {
        (WebPage page, RecordingEditor editor) = Edited(Field);
        using (page)
        {
            Assert.Equal("hide t", Scroll(page, editor, 1000));
            FormFieldState field = page.FocusedField!;
            switch (how)
            {
                case "edit":
                    page.SetFieldValue(field, "a", 1);
                    break;
                case "compose":
                    page.ShowEditedField();
                    break;
                case "text":
                    Assert.True(page.DispatchTextInput("a"));
                    break;
                default:
                    Assert.False(Key(page, "z", WebModifiers.Control, 'Z'));
                    if (!shows)
                    {
                        page.SetFieldValue(field, "a", 1);
                        break;
                    }
                    page.DispatchKeyUp(new WebKeyEvent("z", WebModifiers.Control) { KeyCode = 'Z' });
                    page.SetFieldValue(field, "a", 1);
                    break;
            }
            page.Update();
            Assert.Equal(shows ? "open t" : "", Taken(editor));
            Assert.Equal(shows, page.Frame!.ScrollY < 200);
        }
    }

    // The editor holds the field's text while it is hidden too, for the key that comes next.
    [Fact]
    public void A_hidden_editor_hears_of_a_value_a_script_sets()
    {
        (WebPage page, RecordingEditor editor) = Edited(Field);
        using (page)
        {
            Assert.Equal("hide t", Scroll(page, editor, 1000));
            page.SetFieldValue(page.FocusedField!, "script");
            page.Update();
            Assert.Equal("hide t", Taken(editor));
            page.Update();
            Assert.Equal("", Taken(editor));
        }
    }

    // The first key that edits brings the field and its editor into view, as in Chrome 150.
    [Fact]
    public void A_field_focused_out_of_view_has_its_editor_from_the_first_key()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + Field + "<script>0</script>", Options(editor));
        using WebPage opened = page;
        page.ScrollBy(0, 1000);
        page.Update();
        page.Dom!.Engine.Evaluate("document.querySelector('#t').focus({ preventScroll: true })");
        page.Update();
        Assert.Equal("", Taken(editor));

        Key(page, "a", code: 'A');
        page.Update();
        Assert.Equal("open t", Taken(editor));
        Assert.True(page.Frame!.ScrollY < 200);
    }

    // The corners of a round field, or of a round box that clips it, are no part of it, and nothing covers them.
    [Theory]
    [InlineData("height: 40px; border: 0; padding: 0 12px; border-radius: 20px", "")]
    [InlineData(
        "height: 40px; border: 0; padding: 0 2px; width: 100%; box-sizing: border-box",
        "border-radius: 20px; overflow: hidden"
    )]
    public void The_editor_follows_a_round_field(string field, string around)
    {
        (WebPage page, RecordingEditor editor) = Edited(
            $"<div style='height: 100px'></div><div style='{around}'><input id=t style='display: block; {field}'></div>" + Tall
        );
        using (page)
        {
            Assert.Equal("open t", Scroll(page, editor, 50));
            Assert.Equal("open t", Scroll(page, editor, 50));
            Assert.Equal("hide t", Scroll(page, editor, 2));
        }
    }

    [Fact]
    public void A_field_focused_out_of_view_has_no_editor_before_the_whole_of_it_shows()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + Field + "<script>0</script>", Options(editor));
        using WebPage opened = page;
        page.ScrollBy(0, 1000);
        page.Update();
        page.Dom!.Engine.Evaluate("document.querySelector('#t').focus({ preventScroll: true })");
        page.Update();

        Assert.Equal("", Scroll(page, editor, -895));
        Assert.Equal("open t", Scroll(page, editor, -10));
    }

    // As Chrome 150: a line has no use for the keys that turn the page.
    [Fact]
    public void The_page_keys_scroll_the_page_under_the_editor_of_a_line()
    {
        (WebPage page, RecordingEditor editor) = Edited(Field);
        using (page)
        {
            Assert.False(Key(page, "PageDown", WebModifiers.Shift, 0x22));
            Assert.False(Key(page, "PageDown", WebModifiers.Control, 0x22));
            page.Update();
            Assert.Equal("", Taken(editor));
            Assert.True(Key(page, "PageDown", code: 0x22));
            page.Update();
            Assert.Equal("hide t", Taken(editor));
            Assert.True(page.Frame!.ScrollY > 200);
            Assert.True(Key(page, "PageUp", code: 0x21));
            page.Update();
            Assert.Equal("open t", Taken(editor));
        }
    }
}
