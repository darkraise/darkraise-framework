using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// D14: field state lives in core and starts from the markup; clicks, keys and text input change it with input and
// change fired as browsers fire them; the drawn controls paint the state (UX-9).
[Trait("Category", "Webview")]
public sealed class WebFormFieldTests
{
    private const string Base =
        "<style>body { margin: 0; font: 16px/20px sans-serif } input, select, textarea { display: block }</style>";

    [Fact]
    public void Fields_start_from_the_markup()
    {
        (WebPage page, _) = Open(
            Base
                + "<input id=t value=hi placeholder=Name><textarea id=a>\none\ntwo</textarea>"
                + "<select id=s><option>A<option selected>B<option value=c>C</select>"
                + "<input type=checkbox id=c checked><input type=range id=r min=0 max=10><input id=d disabled>"
        );
        using (page)
        {
            FormFieldState text = Field(page, "#t");
            Assert.Equal((FormFieldKind.TextField, "hi", "Name"), (text.Kind, text.Value, text.Placeholder));
            Assert.Equal((FormFieldKind.TextArea, "one\ntwo"), (Field(page, "#a").Kind, Field(page, "#a").Value));
            FormFieldState select = Field(page, "#s");
            Assert.Equal((1, "B"), (select.SelectedIndex, select.Value));
            Assert.Equal(["A", "B", "C"], select.Options);
            Assert.True(Field(page, "#c").IsChecked);
            Assert.Equal("5", Field(page, "#r").Value);
            Assert.True(Field(page, "#d").IsDisabled);
            Assert.Null(page.FieldOf(page.Document!.Body!));
        }
    }

    [Fact]
    public void A_click_toggles_a_checkbox_with_input_then_change()
    {
        (WebPage page, _) = Open(
            Base
                + "<style>:checked { outline: 3px solid red }</style><input type=checkbox id=c><input type=checkbox id=d disabled>"
        );
        using (page)
        {
            List<string> events = RecordEvents(page);
            Click(page, "#c");
            Click(page, "#d");
            Assert.True(Field(page, "#c").IsChecked);
            Assert.False(Field(page, "#d").IsChecked);
            Assert.Equal(["input c", "change c"], events);
            Assert.Equal("solid", Computed(page, "#c", "outline-style"));
            DisplayList frame = Assert.IsType<DisplayList>(page.Update());
            Assert.True(FieldItem(frame, page, "#c").IsChecked);

            // The press on the disabled one took the focus away; Space toggles the focused checkbox back.
            Assert.Null(page.FocusedElement);
            Assert.True(page.FocusElement("#c"));
            Assert.True(Key(page, " "));
            Assert.False(Field(page, "#c").IsChecked);
        }
    }

    [Fact]
    public void A_click_on_a_label_activates_its_control()
    {
        (WebPage page, _) = Open(
            Base
                + "<label id=l1 for=c>Agree</label><input type=checkbox id=c>"
                + "<label id=l2><input type=checkbox id=d> Nested</label>"
        );
        using (page)
        {
            Click(page, At(page, "Agree", 1));
            Click(page, At(page, "Nested", 2));
            Assert.True(Field(page, "#c").IsChecked);
            Assert.True(Field(page, "#d").IsChecked);
        }
    }

    private const string LabelledField = "<div><label for=f>Name of person</label><input id=f value=field></div>";
    private const string FieldInLabel = "<div><label>Name of person<input id=f value=field></label></div>";
    private const string LabelledCheck = "<div><label for=f>Name of person</label><input type=checkbox id=f></div>";
    private const string CheckInLabel = "<div><label>Name of person<input type=checkbox id=f></label></div>";
    private const string UnselectableField =
        "<div><label for=f style='user-select: none'>Name of person</label><input id=f value=field></div>";
    private const string UnselectableCheck =
        "<div><label for=f style='user-select: none'>Name of person</label><input type=checkbox id=f></div>";
    private const string UnselectablePart =
        "<div><label for=f><span style='user-select: none'>Name of person</span> tail</label><input type=checkbox id=f></div>";
    private const string SelectablePart =
        "<div><label for=f style='user-select: none'><span style='user-select: text'>Name of person</span></label><input type=checkbox id=f></div>";

    // Measured in Chrome with real mouse events: a click that leaves text selected in the label does not focus the control,
    // and a double click's still click it, so a checkbox changes twice.
    [Theory]
    [InlineData(LabelledField, 1, "", true, false)]
    [InlineData(LabelledField, 2, "Name", false, false)]
    [InlineData(LabelledField, 3, "Name of person", false, false)]
    [InlineData(FieldInLabel, 1, "", true, false)]
    [InlineData(FieldInLabel, 2, "Name", false, false)]
    [InlineData(FieldInLabel, 3, "Name of person", false, false)]
    [InlineData(LabelledCheck, 1, "", true, true)]
    [InlineData(LabelledCheck, 2, "Name", false, false)]
    [InlineData(LabelledCheck, 3, "Name of person", false, true)]
    [InlineData(CheckInLabel, 2, "Name", false, false)]
    [InlineData(UnselectableField, 2, "", true, false)]
    [InlineData(UnselectableField, 3, "", true, false)]
    [InlineData(UnselectableCheck, 2, "", true, false)]
    [InlineData(UnselectableCheck, 3, "", true, true)]
    [InlineData(UnselectablePart, 2, "", true, false)]
    [InlineData(SelectablePart, 2, "Name", true, false)]
    public void A_click_that_selects_text_of_a_label_leaves_the_focus(
        string markup,
        int clicks,
        string selected,
        bool focused,
        bool isChecked
    )
    {
        (WebPage page, _) = Open(Base + markup);
        using (page)
        {
            Clicks(page, At(page, "Name", 2), clicks);
            Assert.Equal(selected, page.SelectedText);
            Assert.Equal(focused ? "f" : null, page.FocusedElement?.Id);
            Assert.Equal(isChecked, Field(page, "#f").IsChecked);
        }
    }

    // As in Chrome: one click that selects, by a drag or with Shift, does nothing to the control.
    [Theory]
    [InlineData(LabelledField, false)]
    [InlineData(FieldInLabel, false)]
    [InlineData(LabelledCheck, true)]
    [InlineData(CheckInLabel, true)]
    public void A_drag_or_a_Shift_click_that_selects_text_of_a_label_does_not_click_its_control(string markup, bool checks)
    {
        (WebPage page, _) = Open(Base + "<p>alpha beta</p>" + markup);
        using (page)
        {
            Drag(page, At(page, "Name", 0), At(page, "Name of", 4));
            Expect("Name", focused: null, isChecked: false);

            Click(page, At(page, "alpha", 8));
            Click(page, At(page, "Name", 2), modifiers: WebModifiers.Shift);
            Expect("ta\nNa", focused: null, isChecked: false);

            // A plain click ends the selection, and is one on the control as ever; so is a drag that comes back.
            Click(page, At(page, "Name", 2));
            Expect("", focused: "f", checks);
            Down(page, At(page, "Name", 0));
            Move(page, At(page, "Name", 3), WebPointerButton.Primary);
            Move(page, At(page, "Name", 0), WebPointerButton.Primary);
            Up(page, At(page, "Name", 0));
            Expect("", focused: "f", isChecked: false);
        }

        void Expect(string selected, string? focused, bool isChecked)
        {
            Assert.Equal(selected, page.SelectedText);
            Assert.Equal(focused, page.FocusedElement?.Id);
            Assert.Equal(isChecked, Field(page, "#f").IsChecked);
        }
    }

    // As in Chrome: what the user acts on in a label keeps the click, and so does text one click selects.
    [Theory]
    [InlineData("<details open><summary>more</summary><span id=i>inner</span></details>", false)]
    [InlineData("<video controls id=i width=300 height=100></video>", false)]
    [InlineData("<video id=i width=300 height=100></video>", true)]
    [InlineData("<span id=i style='user-select: all'>check me</span>", false)]
    public void A_click_in_a_label_may_be_none_on_its_control(string content, bool isChecked)
    {
        (WebPage page, _) = Open(Base + $"<label>name {content}<input type=checkbox id=f></label>");
        using (page)
        {
            Click(page, "#i");
            Assert.Equal(isChecked, Field(page, "#f").IsChecked);
        }
    }

    // As in Chrome: a selection elsewhere stays when the label's text cannot be selected, and the control is clicked.
    [Theory]
    [InlineData(UnselectableCheck)]
    [InlineData(UnselectablePart)]
    public void A_click_on_a_labels_unselectable_text_activates_its_control_beside_a_selection(string markup)
    {
        (WebPage page, _) = Open(Base + "<p>alpha beta</p>" + markup);
        using (page)
        {
            Clicks(page, At(page, "alpha", 7), 2);
            Click(page, At(page, "Name", 2));
            Assert.Equal("beta", page.SelectedText);
            Assert.Equal("f", page.FocusedElement?.Id);
            Assert.True(Field(page, "#f").IsChecked);
        }
    }

    [Fact]
    public void Labels_that_name_each_other_or_wrap_meters_activate_nothing_and_end()
    {
        (WebPage page, _) = Open(
            Base
                + "<label id=a for=b>First</label><label id=b for=a>Second</label>"
                + "<label for=m2>Outer <label for=m1>Inner <meter id=m2></meter></label><meter id=m1></meter></label>"
                + "<label for=p>Para</label><p id=p>p</p>"
        );
        using (page)
        {
            Click(page, At(page, "First", 1));
            Click(page, At(page, "Inner", 1));
            Click(page, At(page, "Outer", 1));
            Click(page, At(page, "Para", 1));
            Assert.Null(page.FocusedField);
        }
    }

    [Fact]
    public void Radios_check_one_of_their_group_and_arrows_move_within_it()
    {
        (WebPage page, _) = Open(
            Base
                + "<input type=radio name=g id=r1 checked><input type=radio name=g id=r2><input type=radio name=g id=r3>"
                + "<input type=radio name=h id=other checked>"
        );
        using (page)
        {
            List<string> events = RecordEvents(page);
            Click(page, "#r2");
            Assert.Equal([false, true, false, true], Checked(page, "#r1", "#r2", "#r3", "#other"));
            Assert.True(Key(page, "ArrowDown"));
            Assert.Equal([false, false, true, true], Checked(page, "#r1", "#r2", "#r3", "#other"));
            Assert.Same(Field(page, "#r3"), page.FocusedField);
            Key(page, "ArrowRight");
            Assert.Equal([true, false, false, true], Checked(page, "#r1", "#r2", "#r3", "#other"));
            Key(page, "ArrowUp");
            Assert.Equal([false, false, true, true], Checked(page, "#r1", "#r2", "#r3", "#other"));
            Assert.Equal(
                ["input r2", "change r2", "input r3", "change r3", "input r1", "change r1", "input r3", "change r3"],
                events
            );
        }
    }

    [Fact]
    public void A_focused_range_moves_by_its_step_by_a_tenth_and_to_its_ends()
    {
        (WebPage page, _) = Open(Base + "<input type=range id=r min=0 max=100 step=5 value=50>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            Key(page, "Tab");
            var values = new List<string>();
            foreach (
                string key in new[] { "ArrowRight", "ArrowUp", "ArrowLeft", "ArrowDown", "PageUp", "PageDown", "End", "Home" }
            )
            {
                Assert.True(Key(page, key));
                values.Add(Field(page, "#r").Value);
            }
            Assert.Equal(["55", "60", "55", "50", "60", "50", "100", "0"], values);
            Assert.Equal(16, events.Count);
            Assert.Equal(0, FieldItem(Assert.IsType<DisplayList>(page.Update()), page, "#r").Value);
        }
    }

    [Fact]
    public void A_range_thumb_follows_a_drag_and_changes_once_on_release()
    {
        (WebPage page, _) = Open(Base + "<input type=range id=r min=0 max=100 step=10>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            DisplayRect track = FieldItem(page.Frame!, page, "#r").Bounds;
            float y = track.Y + track.Height / 2;
            Down(page, (track.X + 0.31f * track.Width, y));
            Assert.Equal("30", Field(page, "#r").Value);
            Move(page, (track.X + 0.79f * track.Width, y), WebPointerButton.Primary);
            Assert.Equal("80", Field(page, "#r").Value);
            Move(page, (track.X + 2 * track.Width, y), WebPointerButton.Primary);
            Up(page, (track.X + 2 * track.Width, y));
            Assert.Equal("100", Field(page, "#r").Value);
            Assert.Equal(["input r", "input r", "input r", "change r"], events);
            Assert.Equal(1, FieldItem(Assert.IsType<DisplayList>(page.Update()), page, "#r").Value);
        }
    }

    // Chrome 150 has a 16 pixel thumb inside the control, whatever the control's height.
    [Fact]
    public void A_range_follows_the_centre_of_its_thumb_and_a_press_on_it_changes_nothing()
    {
        (WebPage page, _) = Open(Base + "<input type=range id=r value=0 style='width: 200px; height: 8px; margin: 20px 0'>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            float y = Box(page, "#r").Y + 4;
            foreach (float x in new[] { 1f, 15, 12 })
                Click(page, (x, y - 7));
            Assert.Empty(events);
            foreach (
                (float x, string value) in new[] { (20f, "7"), (50, "23"), (100, "50"), (150, "77"), (180, "93"), (195, "100") }
            )
            {
                Click(page, (x, y));
                Assert.Equal(value, Field(page, "#r").Value);
                page.Update();
            }
            events.Clear();
            Down(page, (195, y));
            Move(page, (185, y), WebPointerButton.Primary);
            Up(page, (185, y));
            Assert.Equal("96", Field(page, "#r").Value);
            Assert.Equal(["input r", "change r"], events);
        }
    }

    [Fact]
    public void A_transform_moves_the_places_of_its_fields()
    {
        (WebPage page, _) = Open(
            Base
                + "<style>input, select, textarea { margin: 0; border: 0; padding: 0; font: inherit; width: 200px }</style>"
                + "<div style='transform: translate(40px, 30px)'><input type=range id=r style='height: 20px'>"
                + "<input id=t value=abcdefgh><textarea id=a rows=3>first line\nsecond</textarea>"
                + "<select id=s size=3><option>one<option>two<option>three</select></div>"
        );
        using (page)
        {
            Click(page, (190, 40));
            Assert.Equal("77", Field(page, "#r").Value);
            Click(page, Moved("abcdefgh", 5));
            Assert.Equal(5, Field(page, "#t").SelectionStart);
            Click(page, Moved("second", 3));
            Assert.Equal(14, Field(page, "#a").SelectionStart);
            Click(page, Moved("three", 1));
            Assert.Equal("three", Field(page, "#s").Value);
        }

        (float X, float Y) Moved(string text, int index)
        {
            (float x, float y) = At(page, text, index);
            return (x + 40, y + 30);
        }
    }

    [Fact]
    public void Typing_edits_a_focused_text_field_and_change_fires_when_it_loses_focus()
    {
        (WebPage page, _) = Open(Base + "<input id=t><textarea id=a></textarea>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            Click(page, "#t");
            FormFieldState field = Assert.IsType<FormFieldState>(page.FocusedField);
            Assert.True(page.DispatchTextInput("ab"));
            Assert.Equal(("ab", 2, 2), (field.Value, field.SelectionStart, field.SelectionEnd));
            Key(page, "Backspace");
            Key(page, "ArrowLeft");
            page.DispatchTextInput("x");
            Assert.Equal("xa", field.Value);
            page.SetFieldSelection(field, 0, 2);
            page.DispatchTextInput("z");
            Assert.Equal("z", field.Value);
            Key(page, "Home");
            Key(page, "Delete");
            Assert.Equal("", field.Value);
            page.DispatchTextInput("q");
            // Arrows belong to the field, not to page scrolling.
            Assert.True(Key(page, "ArrowDown"));
            Key(page, "Tab");
            Assert.False(field.IsFocused);

            Assert.Same(Field(page, "#a"), page.FocusedField);
            Key(page, "Enter");
            page.DispatchTextInput("one");
            Key(page, "Enter");
            page.DispatchTextInput("two");
            Assert.Equal("\none\ntwo", Field(page, "#a").Value);
            Click(page, (790, 590));
            Assert.Null(page.FocusedField);
            Assert.False(page.DispatchTextInput("ignored"));

            Assert.Equal(
                [
                    "input t",
                    "input t",
                    "input t",
                    "input t",
                    "input t",
                    "input t",
                    "change t",
                    "input a",
                    "input a",
                    "input a",
                    "input a",
                    "change a",
                ],
                events
            );
        }
    }

    [Fact]
    public void Set_field_value_is_a_user_edit_and_selection_is_clamped()
    {
        (WebPage page, _) = Open(Base + "<input id=t value=start>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            Click(page, "#t");
            FormFieldState field = page.FocusedField!;
            page.SetFieldValue(field, "edited");
            Assert.Equal(("edited", 6, 6), (field.Value, field.SelectionStart, field.SelectionEnd));
            page.SetFieldSelection(field, 4, 99);
            Assert.Equal((4, 6), (field.SelectionStart, field.SelectionEnd));
            page.SetFieldValue(field, "edited");
            Key(page, "Enter");
            Assert.Equal(["input t", "change t"], events);
        }
    }

    [Fact]
    public void Setting_a_range_is_a_whole_edit()
    {
        (WebPage page, _) = Open(Base + "<input id=r type=range min=0 max=100 step=10 value=50>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            page.SetFieldValue(Field(page, "#r"), "32");
            page.SetFieldValue(Field(page, "#r"), "30");
            Assert.Equal(("30", "input r, change r"), (Field(page, "#r").Value, string.Join(", ", events)));
        }
    }

    // UX-3a: the host shows the options; a page taller than the view shows that Space does not scroll it.
    [Fact]
    public void A_click_enter_space_and_alt_down_ask_the_host_for_a_select_s_options()
    {
        var host = new RecordingEditor();
        (WebPage page, _) = Open(
            Base
                + "<label id=l for=s>Size</label><select id=s><option>A<option>B</select><select id=off disabled><option>A</select>"
                + "<p id=text>Some text</p><div style='height: 3000px'></div>",
            Options(host)
        );
        using (page)
        {
            Click(page, "#s");
            foreach (string key in new[] { "Enter", " " })
                Assert.True(Key(page, key));
            Assert.True(Key(page, "ArrowDown", WebModifiers.Alt));
            Assert.Equal(Enumerable.Repeat("options s True", 4), host.Calls);
            host.Calls.Clear();

            page.DispatchKey(new WebKeyEvent(" ") { IsRepeat = true });
            Click(page, "#l");
            Click(page, "#off");
            Drag(page, At(page, "Some text", 0), Centre(page, "#s"));
            page.Update();
            Assert.Empty(host.Calls);
            Assert.Equal((0f, "A"), (page.Frame!.ScrollY, Field(page, "#s").Value));
        }
    }

    [Theory]
    [InlineData("keydown")]
    [InlineData("mousedown")]
    [InlineData("pointerdown")]
    public void A_script_can_keep_a_select_s_options_shut(string type)
    {
        var host = new RecordingEditor();
        (WebPage page, _) = Open(
            Base
                + "<select id=s><option>A<option>B</select><script>document.querySelector('select').addEventListener('"
                + type
                + "', e => e.preventDefault());</script>",
            Options(host)
        );
        using (page)
        {
            Assert.True(page.FocusElement("#s"));
            Assert.True(Key(page, "Enter"));
            Click(page, "#s");
            Assert.Equal(["options s True"], host.Calls);
        }
    }

    [Fact]
    public void A_select_chooses_by_index_or_by_arrows_when_focused()
    {
        (WebPage page, _) = Open(Base + "<select id=s><option>A<option>B<option disabled>X<option>C</select>");
        using (page)
        {
            List<string> events = RecordEvents(page);
            FormFieldState select = Field(page, "#s");
            page.SetSelectedIndex(select, 3);
            Assert.Equal((3, "C"), (select.SelectedIndex, select.Value));
            Key(page, "Tab");
            Key(page, "ArrowUp");
            Assert.Equal("B", select.Value);
            Key(page, "ArrowDown");
            Assert.Equal("C", select.Value);
            Assert.Equal(["input s", "change s", "input s", "change s", "input s", "change s"], events);
            Assert.Throws<ArgumentOutOfRangeException>(() => page.SetSelectedIndex(select, 4));
        }
    }

    private const string Berries =
        "<option>Apple<option>Banana<option disabled>Blackberry<option>Blueberry<option>Cherry<option>Date<option>bl 2<option disabled>End";

    // The options after each key as Chrome 150 chooses them; '|' lets more than a second pass.
    [Theory]
    [InlineData("<select id=s>", "End Home ArrowRight ArrowLeft", "bl 2,Apple,Banana,Apple")]
    [InlineData("<select id=s>", "PageDown PageDown PageUp PageUp", "Blueberry,bl 2,Blueberry,Apple")]
    [InlineData("<select id=s>", "b l | B L U | c", "Banana,Blueberry,bl 2,bl 2,Blueberry,Cherry")]
    [InlineData("<select id=s>", "b b b b | q", "Banana,Blueberry,bl 2,Banana,Banana")]
    [InlineData("<select id=s>", "b l Space 2", "Banana,Blueberry,bl 2,bl 2")]
    [InlineData("<select id=s size=4>", "Home PageDown PageDown PageUp PageUp", "Apple,Blueberry,bl 2,Blueberry,Apple")]
    [InlineData("<select id=s size=3>", "Home PageDown PageUp c", "Apple,Banana,Apple,Cherry")]
    public void A_focused_select_moves_by_keys_and_by_its_labels_first_letters(string select, string keys, string expected)
    {
        (WebPage page, ManualWebHost host) = Open(Base + select + Berries + "</select>");
        using (page)
        {
            Assert.True(page.FocusElement("#s"));
            var values = new List<string>();
            foreach (string key in keys.Split(' '))
            {
                if (key == "|")
                {
                    host.Advance(TimeSpan.FromSeconds(1.1));
                    continue;
                }
                Assert.True(Key(page, key == "Space" ? " " : key));
                values.Add(Field(page, "#s").Value);
            }
            Assert.Equal(expected, string.Join(',', values));
        }
    }

    [Fact]
    public void A_list_box_paints_its_options_and_chooses_by_click_and_keys()
    {
        (WebPage page, _) = Open(
            Base + "<select id=s size=3><option>Ant<option selected>Bee<option disabled>Cat<option>Dog<option>Eel</select>"
        );
        using (page)
        {
            List<string> events = RecordEvents(page);
            FormFieldState list = Field(page, "#s");
            Assert.Equal(["Ant", "Bee", "Cat"], TextIn(page.Frame!, page, "#s").Select(run => run.Text));
            Assert.Equal(1, SelectedRow(page));

            Click(page, At(page, "Ant", 1));
            Assert.Equal("Ant", list.Value);
            Click(page, At(page, "Cat", 1));
            Assert.Equal("Ant", list.Value);
            foreach ((string key, string value) in new[] { ("ArrowDown", "Bee"), ("ArrowDown", "Dog"), ("End", "Eel") })
            {
                Assert.True(Key(page, key));
                Assert.Equal(value, list.Value);
            }
            page.Update();
            // The chosen option is scrolled into view, and a click counts from the rows shown.
            Assert.Equal(["Cat", "Dog", "Eel"], TextIn(page.Frame!, page, "#s").Select(run => run.Text));
            Assert.Equal(2, SelectedRow(page));
            Click(page, At(page, "Dog", 1));
            Assert.Equal("Dog", list.Value);
            Key(page, "Home");
            Assert.Equal("Ant", list.Value);
            Assert.Equal(12, events.Count);
        }
    }

    [Fact]
    public void A_list_box_that_takes_several_paints_each_chosen_option()
    {
        (WebPage page, _) = Open(
            Base + "<select id=s multiple size=3><option selected>Ant<option>Bee<option selected>Cat</select>"
        );
        using (page)
        {
            var select = Element(page, "#s");
            // The first is the box's own background.
            IEnumerable<FillItem> Rows() => page.Frame!.Items.OfType<FillItem>().Where(item => item.Element == select).Skip(1);
            Assert.Equal(2, Rows().Count());
            Click(page, At(page, "Bee", 1));
            page.Update();
            Assert.Equal(1, SelectedRow(page));
            Assert.Single(Rows());
        }
    }

    [Fact]
    public void A_read_only_field_takes_the_focus_but_no_edit()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + "<input id=t readonly value=abc><textarea id=a readonly>one</textarea>", Options(editor));
        using (page)
        {
            List<string> events = RecordEvents(page);
            foreach (string id in new[] { "#t", "#a" })
            {
                Click(page, id);
                page.Update();
                Assert.Same(Field(page, id), page.FocusedField);
                Assert.False(page.DispatchTextInput("x"));
                foreach (string key in new[] { "Backspace", "Home", "Delete", "Enter" })
                    Key(page, key);
                Assert.Equal((0, 0), (page.FocusedField!.SelectionStart, page.FocusedField.SelectionEnd));
            }
            Assert.Equal(("abc", "one"), (Field(page, "#t").Value, Field(page, "#a").Value));
            Assert.Empty(events);
            Assert.Empty(editor.Calls);
        }
    }

    // 3 x 0.1 is a little more than 0.3 in binary.
    [Theory]
    [InlineData("0", "0.3", "0.1", "0.3")]
    [InlineData("0", "1", "0.1", "1")]
    [InlineData("0", "10", "3", "9")]
    public void A_range_reaches_the_last_step_up_to_its_maximum(string min, string max, string step, string expected)
    {
        (WebPage page, _) = Open(Base + $"<input type=range id=r min={min} max={max} step={step} value={min}>");
        using (page)
        {
            Key(page, "Tab");
            Key(page, "End");
            Assert.Equal(expected, Field(page, "#r").Value);
        }
    }

    [Fact]
    public void Fields_paint_their_value_placeholder_or_chosen_option()
    {
        (WebPage page, _) = Open(
            Base
                + "<style>::placeholder { color: rgb(0, 128, 0) }</style>"
                + "<input id=t value='typed'><input id=p placeholder='Your name'><input id=w type=password value=abc>"
                + "<select id=s><option>Low<option selected>High</select><textarea id=a>one\ntwo</textarea>"
        );
        using (page)
        {
            DisplayList frame = page.Frame!;
            Assert.Equal(["typed"], TextIn(frame, page, "#t").Select(run => run.Text));
            TextRunItem placeholder = Assert.Single(TextIn(frame, page, "#p"));
            Assert.Equal(("Your name", new DisplayColor(0, 128 / 255f, 0, 1)), (placeholder.Text, placeholder.Color));
            Assert.True(FieldItem(frame, page, "#p").IsPlaceholder);
            Assert.Equal(["\u2022\u2022\u2022"], TextIn(frame, page, "#w").Select(run => run.Text));
            Assert.Equal(["High"], TextIn(frame, page, "#s").Select(run => run.Text));
            Assert.Equal(["one", "two"], TextIn(frame, page, "#a").Select(run => run.Text));
            Assert.Equal("High", FieldItem(frame, page, "#s").Text);

            page.SetFieldValue(Field(page, "#t"), "changed");
            Assert.Equal(["changed"], TextIn(Assert.IsType<DisplayList>(page.Update()), page, "#t").Select(run => run.Text));
        }
    }

    [Theory]
    [InlineData("input", "text-indent:30px", "hhh", 30, 30, 1)]
    [InlineData("input", "text-align:right;opacity:.5", "hhh", 270, 30, 0.5f)]
    [InlineData("input", "text-transform:uppercase", "HHH", 0, 30, 1)]
    [InlineData("input", "font-size:20px;letter-spacing:5px", "hhh", 0, 75, 1)]
    [InlineData("textarea", "font-size:20px;letter-spacing:5px", "hhh", 0, 75, 1)]
    public void A_placeholder_is_set_in_its_own_style(string tag, string style, string shown, float x, float width, float alpha)
    {
        (WebPage page, _) = Open(
            "<!doctype html><style>body{margin:0}input,textarea{display:block;border:0;padding:0;width:300px;height:60px;"
                + $"font:10px monospace}}::placeholder{{color:red;{style}}}</style><{tag} id=p placeholder=hhh></{tag}>"
        );
        using (page)
        {
            TextRunItem text = Assert.Single(TextIn(page.Frame!, page, "#p"));
            Assert.Equal((shown, new DisplayColor(1, 0, 0, alpha)), (text.Text, text.Color));
            Assert.Equal((x, width), (text.X, text.Advances.Sum()));
        }
    }

    [Fact]
    public void A_summary_click_or_key_toggles_its_details()
    {
        (WebPage page, _) = Open(
            Base + "<details id=d><summary id=s>More</summary><p id=inner>Hidden</p></details><div id=after>x</div>"
        );
        using (page)
        {
            float closed = Box(page, "#after").Y;
            Click(page, At(page, "More", 1));
            Assert.True(Element(page, "#d").HasAttribute("open"));
            page.Update();
            Assert.True(Box(page, "#after").Y > closed);
            Key(page, "Enter");
            Assert.False(Element(page, "#d").HasAttribute("open"));
            page.Update();
            Assert.Equal(closed, Box(page, "#after").Y);
        }
    }

    [Fact]
    public void Submitting_a_form_is_refused_and_reported()
    {
        (WebPage page, _) = Open(Base + "<form><input type=submit id=go value=Send></form>");
        using (page)
        {
            Click(page, "#go");
            Assert.Contains(
                page.Report.Items,
                row => row.Kind == PageIssueKind.Html && row.Message == "Form submission is not supported: the form was not sent."
            );
        }
    }

    private static FormFieldState Field(WebPage page, string selector) =>
        Assert.IsType<FormFieldState>(page.FieldOf(Element(page, selector)));

    private static FormFieldItem FieldItem(DisplayList frame, WebPage page, string selector) =>
        frame.Items.OfType<FormFieldItem>().Single(item => item.Element == Element(page, selector));

    private static List<TextRunItem> TextIn(DisplayList frame, WebPage page, string selector) =>
        [.. frame.Items.OfType<TextRunItem>().Where(run => run.Element == Element(page, selector))];

    // The row of a list box's chosen option, counted from the top of what it shows.
    private static int SelectedRow(WebPage page)
    {
        FillItem fill = page.Frame!.Items.OfType<FillItem>().Last(item => item.Element == Element(page, "#s"));
        return (int)MathF.Round((fill.Bounds.Y - FieldItem(page.Frame, page, "#s").Bounds.Y) / fill.Bounds.Height);
    }

    private static bool[] Checked(WebPage page, params string[] selectors) =>
        [.. selectors.Select(selector => Field(page, selector).IsChecked)];

    [Theory]
    [InlineData("<input id=t maxlength=4>", "abcdefg", "abcd")]
    [InlineData("<input id=t maxlength=4 value=abcdef>", "x", "abcdef")]
    [InlineData("<input id=t maxlength=2>", "a\U0001F600", "a")]
    [InlineData("<textarea id=t maxlength=3></textarea>", "ab\ncd", "ab\n")]
    [InlineData("<input id=t type=number maxlength=1>", "a1b2.5e-3x", "12.5e-3")]
    [InlineData("<input id=t maxlength=-1>", "abc", "abc")]
    public void A_user_s_text_is_held_to_what_the_field_takes(string field, string text, string expected)
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(Base + field, Options(editor));
        using (page)
        {
            Click(page, "#t");
            Assert.True(page.DispatchTextInput(text));
            Assert.Equal(expected, Field(page, "#t").Value);
        }
        (page, _) = Open(Base + field, Options(editor));
        using (page)
        {
            Click(page, "#t");
            page.Update();
            editor.Calls.Clear();
            FormFieldState state = Field(page, "#t");
            string before = state.Value;
            page.SetFieldValue(state, before + text, caret: before.Length + text.Length);
            page.Update();
            Assert.Equal((expected, expected.Length), (state.Value, state.SelectionStart));
            // The editor shows what was left out until it is given the value.
            Assert.Equal(expected == before + text ? 0 : 1, editor.Calls.Count);
        }
    }

    [Fact]
    public void Text_left_out_in_the_middle_leaves_the_caret_before_what_follows()
    {
        (WebPage page, _) = Open(Base + "<input id=t maxlength=5 value=abcd>");
        using (page)
        {
            FormFieldState field = Field(page, "#t");
            page.SetFieldValue(field, "abXYZcd", caret: 5);
            Assert.Equal(("abXcd", 3), (field.Value, field.SelectionStart));
            // Text already too long can still be made shorter.
            field.SetText("abcdefgh");
            page.SetFieldValue(field, "abcdegh", caret: 5);
            Assert.Equal("abcdegh", field.Value);
        }
    }

    // As Chrome 150 steps them, with one input and one change for each.
    [Theory]
    [InlineData("value=5 min=1 max=6", "ArrowUp ArrowUp", "6")]
    [InlineData("", "ArrowDown", "-1")]
    [InlineData("step=0.1 value=0.1", "ArrowUp ArrowUp", "0.3")]
    [InlineData("step=2 value=3.4", "ArrowUp", "5.4")]
    [InlineData("min=0 step=4 value=5", "ArrowDown", "4")]
    [InlineData("max=-3", "ArrowUp", "-3")]
    [InlineData("min=3 max=1", "ArrowUp", "")]
    [InlineData("value=1 step=1e-28 max=79228162514264337593543950335", "ArrowUp", "1.0000000000000000000000000001")]
    [InlineData("value=79228162514264337593543950335", "ArrowUp", "79228162514264337593543950335")]
    [InlineData("value=5 readonly", "ArrowUp", "5")]
    public void Arrows_step_a_number_field(string attributes, string keys, string expected)
    {
        (WebPage page, _) = Open(Base + $"<input id=t type=number {attributes}>");
        using (page)
        {
            string before = Field(page, "#t").Value;
            List<string> events = RecordEvents(page);
            Click(page, "#t");
            foreach (string key in keys.Split(' '))
                Assert.True(Key(page, key));
            Assert.Equal(expected, Field(page, "#t").Value);
            Assert.Equal(expected != before, events is ["input t", "change t", ..]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("<script></script>")]
    public void Details_of_one_name_open_one_at_a_time(string script)
    {
        (WebPage page, _) = Open(
            Base
                + "<details name=f open id=d1><summary id=s1>1</summary></details><details name=f open id=d2><summary id=s2>2</summary></details>"
                + "<details name=g open id=d3><summary>3</summary></details><details open id=d4><summary>4</summary></details>"
                + "<details open id=d5><summary>5</summary></details>"
                + script
        );
        using (page)
        {
            Assert.Equal("d1 d3 d4 d5", OpenDetails(page));
            Click(page, "#s2");
            Assert.Equal("d2 d3 d4 d5", OpenDetails(page));
        }
    }

    private static string OpenDetails(WebPage page) =>
        string.Join(' ', page.Document!.QuerySelectorAll("details[open]").Select(details => details.Id));

    // As browsers read a file with Windows line endings.
    [Fact]
    public void Line_endings_are_line_feeds()
    {
        (WebPage page, _) = Open(
            "<textarea id=a>\r\none\r\ntwo\rthree</textarea><pre id=p>\r\na\r\nb</pre><div id=d></div>"
                + "<script>d.innerHTML = '<pre>\\r\\nx\\r\\ny</pre>'; var seen = JSON.stringify([a.value, p.textContent, d.textContent])</script>"
        );
        using (page)
            Assert.Equal("""["one\ntwo\nthree","a\nb","x\ny"]""", page.Dom!.Engine.Evaluate("seen").Value.ToString());
    }
}
