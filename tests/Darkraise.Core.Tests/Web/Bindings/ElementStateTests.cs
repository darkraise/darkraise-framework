using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// What element members share with the page: fields the user edits, styles and layout that follow, images, storage kept
// for a file, handler attributes' reports, and the caps of D10.
[Trait("Category", "Webview")]
public sealed class ElementStateTests
{
    [Fact]
    public void A_field_is_one_state_for_the_user_and_the_script()
    {
        using Scripted.Page page = Scripted.Open(
            "<input id=i value=a><select id=s><option>x<option>y</select>",
            "var i = document.getElementById('i'), s = document.getElementById('s');"
        );
        page.View.FocusElement("#i");
        page.View.DispatchTextInput("b");
        Assert.Equal("ab", page.Eval("i.value"));
        page.Eval("(i.setAttribute('value', 'c'), i.value = 'typed')");
        DisplayList? frame = page.View.Update();
        Assert.Contains(frame!.Items.OfType<TextRunItem>(), run => run.Text == "typed");
        FormFieldState select = page.View.FieldOf(page.View.Document!.GetElementById("s")!)!;
        page.View.SetSelectedIndex(select, 1);
        Assert.Equal("y 1", page.Eval("(s.append(document.createElement('option')), [s.value, s.selectedIndex].join(' '))"));
        Assert.Equal(3, select.Options.Count);
        Assert.Equal("x 0", page.Eval("(s.options[1].remove(), [s.value, s.selectedIndex].join(' '))"));
        Assert.Equal("true", page.Eval("(s.options[1].selected = true, s.querySelector('option:checked') === s.options[1])"));
    }

    [Fact]
    public void Scripted_changes_fire_no_event_and_clicks_do()
    {
        using Scripted.Page page = Scripted.Open("<input id=c type=checkbox>", "var c = document.getElementById('c');");
        var events = new List<string>();
        page.View.EventDispatched += (_, type) => events.Add(type);
        page.Eval("(c.checked = true)");
        Assert.Empty(events);
        page.Eval("c.click()");
        Assert.Equal(["input", "change"], events);
    }

    [Fact]
    public void A_change_of_lang_shows_in_the_letters_under_it()
    {
        using Scripted.Page page = Scripted.Open("<div id=d lang=en><p style='text-transform: uppercase'>i</p></div>", "");
        Assert.Equal("I", Shown(page.View.Frame!));
        page.Eval("(document.getElementById('d').lang = 'tr', 0)");
        Assert.Equal("\u0130", Shown(page.View.Update()!));

        static string Shown(DisplayList list) => Assert.Single(list.Items.OfType<TextRunItem>()).Text;
    }

    [Fact]
    public void A_checkbox_shows_a_dash_from_when_a_script_asks_until_the_next_click()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>:indeterminate { outline: 3px solid red } progress { display: block }</style><input id=c type=checkbox><progress id=p></progress>",
            "var c = document.getElementById('c'), p = document.getElementById('p');"
        );
        (bool IsDash, string Outlines) Shown() =>
            (
                (page.View.Update() ?? page.View.Frame)!.Items.OfType<FormFieldItem>().First().IsIndeterminate,
                page.Eval("[c, p].map(e => getComputedStyle(e).outlineStyle).join()")
            );
        Assert.Equal((false, "none,solid"), Shown());
        page.Eval("(c.indeterminate = true, p.value = 0.5)");
        Assert.Equal((true, "solid,none"), Shown());
        page.Eval("c.click()");
        Assert.Equal((false, "none,none"), Shown());
    }

    [Fact]
    public void Styles_and_markup_a_script_changes_are_laid_out_and_painted()
    {
        using Scripted.Page page = Scripted.Open("<div id=d style='height:10px'></div><p id=p>x</p>");
        page.Eval("(document.getElementById('d').style.height = '50px', document.getElementById('p').innerHTML = '<b>new</b>')");
        DisplayList? frame = page.View.Update();
        TextRunItem run = Assert.Single(frame!.Items.OfType<TextRunItem>());
        Assert.Equal("new", run.Text);
        Assert.InRange(run.LineTop, 50, 90);
    }

    // Which of the details of a page are open after each way a script brings one, as Chrome 150 has them.
    [Theory]
    [InlineData("d.innerHTML = one('k') + one('k') + one('j') + one('')", "1,0,1,1")]
    [InlineData("d.innerHTML = one('k'), d.insertAdjacentHTML('afterbegin', one('k'))", "0,1")]
    [InlineData("d.innerHTML = one('k') + one('j') + one('j'), d.children[1].name = 'k'", "1,0,0")]
    [InlineData("d.innerHTML = one('k'), d.append(d.firstChild)", "1")]
    [InlineData("d.innerHTML = one('k') + one('j'), d.append(tree(one('j') + one('m')))", "1,1,0,1")]
    public void Of_the_details_of_one_name_the_newcomer_closes(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d></div>",
            """
            const d = document.getElementById('d'), one = name => `<details name="${name}" open></details>`;
            const tree = markup => { const e = document.createElement('div'); e.innerHTML = markup; return e; };
            """
        );
        page.View.Dom!.Engine.Evaluate(script);
        Assert.Equal(expected, page.Eval("[...document.querySelectorAll('details')].map(e => +e.open).join()"));
    }

    [Fact]
    public void An_unsupported_style_is_reported_once_whatever_sets_it()
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>", "var d = document.getElementById('d');");
        page.Eval("(d.style.zoom = '2', d.style.setProperty('zoom', 'x'), d.style.width = 'wide', d.style.transition = 'none')");
        Assert.Equal(
            ["Unsupported property zoom.", "Unsupported value width: wide."],
            page.View.Report.Items.Where(item => item.Kind == PageIssueKind.Css && item.Severity == PageIssueSeverity.NotShown)
                .Select(item => item.Message)
        );
    }

    [Theory]
    [InlineData("url(a\\);color:blue)")]
    [InlineData("url(\"a);color:blue\")")]
    public void A_value_cannot_reach_the_declarations_after_it(string value)
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>", "var d = document.getElementById('d');");
        page.Eval($"(d.style.backgroundImage = `{value.Replace("\\", "\\\\", StringComparison.Ordinal)}`)");
        Assert.Equal("url(\"a);color:blue\")|", page.Eval("d.style.backgroundImage + '|' + d.style.color"));
        Assert.Equal("1", page.Eval("(d.setAttribute('style', d.getAttribute('style') + ' '), d.style.length)"));
    }

    [Fact]
    public void An_image_a_script_makes_is_read_and_drawn()
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(
            Path.Combine(folder.Path, "a.png"),
            Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="
            )
        );
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(Scripted.Options([]), host);
        page.LoadHtml(
            "<!doctype html><body><script>var i = new Image(); i.src = 'a.png'; var before = i.complete;</script>",
            folder.Path
        );
        host.RunUntilIdle();
        string Eval(string source) => page.Dom!.Engine.Evaluate($"String({source})").Value.ToString();
        Assert.Equal("false true true", Eval("[before, i.complete, i.naturalWidth > 0].join(' ')"));
        Eval("document.body.append(i)");
        Assert.Contains(page.Update()!.Items.OfType<ImageItem>(), item => item.Source == "a.png");
        Assert.Equal("true", Eval("i.width === i.naturalWidth"));
    }

    [Fact]
    public void An_image_button_has_the_size_of_its_image()
    {
        using var folder = new TempFolder();
        folder.Write("p.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='30' height='12'></svg>");
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(Scripted.Options([]), host);
        page.LoadHtml(
            """
            <!doctype html><body><input type=image id=a src=p.svg><input type=image id=b src=p.svg width=50><input id=c src=p.svg>
            <script>
            var size = i => [i.width, i.height], n = document.createElement('input'), log = '';
            n.type = 'image'; n.onload = () => log += 'load'; n.src = 'p.svg';
            </script>
            """,
            folder.Path
        );
        host.RunUntilIdle();
        page.Update();
        host.RunUntilIdle();
        string Eval(string source) => page.Dom!.Engine.Evaluate($"String({source})").Value.ToString();

        Assert.Equal("30,12,50,20,0,0,30,12,load", Eval("[a, b, c, n].map(size) + ',' + log"));
        Assert.Equal("0,0", Eval("(a.type = 'text', size(a))"));
    }

    [Fact]
    public void Storage_is_kept_for_each_file_while_the_page_lives()
    {
        using var folder = new TempFolder();
        string one = folder.Write("one.html", "<script>var n = +(localStorage.n || 0) + 1; localStorage.n = n;</script>");
        string two = folder.Write("two.html", "<script>var n = localStorage.length;</script>");
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(Scripted.Options([]), host);
        string Load(string path)
        {
            _ = page.LoadAsync(path);
            host.RunUntilIdle();
            return page.Dom!.Engine.Evaluate("String(n)").Value.ToString();
        }
        Assert.Equal(["1", "2", "0", "3"], new[] { one, one, two, one }.Select(Load));
    }

    [Fact]
    public void Handler_attributes_run_without_a_script_element_and_report_where_they_stand()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><html><body>
            <p id=p onclick="return 1 +" ondragstart="x()">x</p><b onclick='missing()'>b</b>
            </body></html>
            """
        );
        Assert.Equal("null", page.Eval("document.getElementById('p').onclick"));
        Assert.Equal("null", page.Eval("document.getElementById('p').onclick"));
        Assert.Equal(
            "ReferenceError",
            page.Eval("(() => { try { document.querySelector('b').onclick() } catch (e) { return e.name } })()")
        );
        Assert.Equal(
            [
                ("Event handler attribute ondragstart does not run: its event is not supported.", "2:1", 1),
                ("SyntaxError: Unexpected end of input", "2:1", 1),
            ],
            page.ScriptIssues.Select(item => (item.Message, item.Location, item.Count))
        );
    }

    [Fact]
    public void An_element_taken_out_loses_the_focus_and_the_pointer()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>button:hover { color: red } div:focus-within { color: red }</style><div id=d><input id=i><button id=b style='display:block;width:100px;height:50px'>b</button></div><p>after</p>",
            "var i = document.getElementById('i'), b = document.getElementById('b'), d = document.getElementById('d');"
        );
        page.View.FocusElement("#i");
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, 20, 40));
        Assert.Equal("true true", page.Eval("[b.matches(':hover'), document.activeElement === i].join(' ')"));
        page.Eval("d.remove()");
        Assert.Equal("true", page.Eval("document.activeElement === document.body"));
        Assert.NotNull(page.View.Update());
        Assert.Null(page.View.FocusedElement);
        Assert.False(page.View.DispatchTextInput("x"));
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, 20, 10));
        page.View.Update();
        Assert.Equal("|false", page.Eval("[i.value, b.matches(':hover')].join('|')"));
        page.Eval("document.body.append(d)");
        Assert.NotNull(page.View.Update());
        Assert.Equal("rgb(0, 0, 0)", page.Eval("getComputedStyle(d).color"));
    }

    [Fact]
    public void Clicks_a_script_repeats_are_reported_once_with_their_count()
    {
        using Scripted.Page page = Scripted.Open(
            "<form><button id=b>Send</button></form>",
            "var b = document.getElementById('b');"
        );
        page.Eval("(() => { for (let i = 0; i < 500; i++) b.click(); })()");
        PageReportItem item = Assert.Single(page.View.Report.Items);
        Assert.Equal(("Form submission is not supported: the form was not sent.", 500), (item.Message, item.Count));
        Assert.Equal(1, page.View.RuntimeIssueCount);
    }

    // Each update meets a style attribute with another unknown property, on an element that then goes away.
    [Fact]
    public void Styles_written_without_end_keep_a_bounded_report()
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>", "var d = document.getElementById('d'), n = 0;");
        page.Eval(
            "(() => { for (let i = 0; i < 6000; i++) { const e = document.createElement('i'); e.setAttribute('style', 'p' + i + ': 1'); d.append(e); } })()"
        );
        page.View.Update();
        Assert.Equal(4096, page.View.Styles!.Issues.Count);
    }

    private const string Big =
        "var r = document.createElement('div'), t = document.createElement('textarea'), s = document.createElement('select'); r.className = 'a '.repeat(600000); for (let i = 0; i < 5000; i++) { r.append(document.createElement('i')); s.append(document.createElement('option')); } t.value = 'x'.repeat(2000000); document.body.append(r, s, t);";

    [Theory]
    [InlineData("r.innerHTML;")]
    [InlineData("r.innerHTML = '<b></b>'.repeat(5000);")]
    [InlineData("r.classList.contains('z'); r.className = 'b' + r.className.slice(1);")]
    [InlineData("t.value = t.value;")]
    [InlineData("s.append(document.createElement('option')); s.value;")]
    [InlineData("s.options.length; s.append(document.createElement('option'));")]
    [InlineData("s.options[4000].index;")]
    [InlineData("r.style.cssText = 'color:red;'.repeat(20000);")]
    [InlineData("r.scrollHeight; r.style.width = n + 'px';")]
    [InlineData("scrollTo(0, n); r.scrollTop = n;")]
    [InlineData("getComputedStyle(r).width; r.style.width = n + 'px';")]
    [InlineData("location.hash = n;")]
    [InlineData("t.scrollHeight;")]
    public void Members_over_large_elements_read_the_clock(string work)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            limits: new WebLimits
            {
                LoadingTaskTimeout = TimeSpan.FromSeconds(1),
                Scripts = new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = long.MaxValue },
            }
        );
        ScriptEngine engine = page.View.Dom!.Engine;
        Assert.Null(engine.Evaluate(Big).Error);
        engine.Evaluate("var n = 0;");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate($"for (;;) {{ n++; {work} }}").Error?.Kind);
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange(engine.Evaluate("n").Value.AsNumber(), 1, 25);
    }

    [Theory]
    [InlineData("for (let i = 0; ; i++) document.body.setAttribute('data-' + i, 'x');")]
    [InlineData("for (;;) document.body.innerHTML += '<p>x</p>'.repeat(1000);")]
    [InlineData(
        "document.body.innerHTML = '<p>' + '<b><i><u><s><em><strong><big><small><code><tt><font><strike>'.repeat(3) + '<p>x'.repeat(20000);"
    )]
    [InlineData("for (let i = 0; ; i++) document.body.style.setProperty('--' + i, 'x');")]
    [InlineData("const t = document.createElement('div'); t.textContent = '<'.repeat(2 ** 24); for (;;) t.innerHTML;")]
    [InlineData(
        "let e = document.createElement('template'); for (;;) { const o = document.createElement('template'); o.content.append(e); e = o; }"
    )]
    public void What_members_make_is_held_to_the_tasks_memory(string work)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            limits: new WebLimits
            {
                Scripts = new ScriptLimits { MaxTaskAllocation = 64 * 1024 * 1024, TaskTimeout = TimeSpan.FromHours(1) },
            }
        );
        ScriptError? error = page.View.Dom!.Engine.Evaluate(Scripted.Held(work)).Error;
        Assert.Equal(
            (ScriptErrorKind.Limit, true),
            (error?.Kind, error?.Message.Contains("in one task", StringComparison.Ordinal))
        );
    }

    // A script can take the prototype of any object it reaches.
    [Theory]
    [InlineData("localStorage")]
    [InlineData("d.style")]
    [InlineData("getComputedStyle(d)")]
    [InlineData("d.dataset")]
    [InlineData("d.classList")]
    [InlineData("d.children")]
    [InlineData("d.childNodes")]
    [InlineData("d.getBoundingClientRect()")]
    [InlineData("d")]
    [InlineData("document")]
    [InlineData("navigator")]
    [InlineData("location")]
    [InlineData("matchMedia('all')")]
    [InlineData("window")]
    public void Objects_without_a_prototype_still_answer(string source)
    {
        using Scripted.Page page = Scripted.Open("<div id=d class=a data-b=c>x</div>", "var d = document.getElementById('d');");
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            $"var keep = Object, o = {source}; keep.setPrototypeOf(o, null); o.foo = 1; o.getItem = 2; "
                + "var seen = [o.foo, 'foo' in o, 'nope' in o, keep.keys(o).length >= 0, delete o.foo, o.nope]; for (const k in o) ; seen.length"
        );
        Assert.Null(result.Error);
        Assert.Equal("6", result.Value.ToString());
        page.View.Update();
    }

    // Storage.prototype can be made to inherit from the storage itself.
    [Fact]
    public void Storage_answers_inside_its_own_prototype_chain()
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            "1||true|a|true|false|function",
            page.Eval(
                "(Object.setPrototypeOf(localStorage, null), Object.setPrototypeOf(Storage.prototype, localStorage), localStorage.a = 1, "
                    + "[localStorage.a, localStorage.b, 'a' in Storage.prototype, Object.keys(localStorage), delete localStorage.a, 'a' in localStorage, "
                    + "typeof Storage.prototype.getItem].join('|'))"
            )
        );
        page.Eval("(Storage.prototype.setItem.call(localStorage, 'getItem', 'x'), localStorage.length)");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes(), 1, 100 * 1024 * 1024);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference MeasuredText(Scripted.Page page)
    {
        page.Eval("(t.value = 'x'.repeat(100000), t.scrollHeight)");
        return new WeakReference(page.View.FieldOf(page.View.Document!.GetElementById("t")!)!.Value);
    }

    [Fact]
    public void A_text_areas_measured_text_is_let_go_with_its_value()
    {
        using Scripted.Page page = Scripted.Open("<textarea id=t></textarea>", "var t = document.getElementById('t');");
        WeakReference text = MeasuredText(page);
        page.Eval("(t.value = '')");
        for (int i = 0; i < 5 && text.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(text.IsAlive);
    }

    // Nested past any native stack: made, copied, written and measured without recursion.
    [Fact]
    public void Templates_nest_to_any_depth()
    {
        using Scripted.Page page = Scripted.Open("");
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            "var e = document.createElement('template'); for (let i = 0; i < 20000; i++) { const o = document.createElement('template'); o.content.append(e); e = o; } var c = e.cloneNode(true); [c.outerHTML.length, c.content.firstChild.content.firstChild.tagName].join()"
        );
        Assert.Null(result.Error);
        Assert.Equal("420021,TEMPLATE", result.Value.ToString());
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes(), 1, 100 * 1024 * 1024);
    }

    [Fact]
    public void A_fields_text_and_the_storage_are_part_of_what_scripts_hold()
    {
        using Scripted.Page page = Scripted.Open("<input id=i>", "var i = document.getElementById('i');");
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Eval("(i.value = 'x'.repeat(1000000), localStorage.a = 'y'.repeat(1000000), 0)");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, 4_000_000, 9_000_000);
    }
}
