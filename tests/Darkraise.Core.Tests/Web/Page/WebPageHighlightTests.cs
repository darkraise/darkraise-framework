using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

/// <summary>Ranges, highlights and how the text under them is drawn; the values are Chrome's.</summary>
[Trait("Category", "Webview")]
public sealed class WebPageHighlightTests
{
    private const string Body =
        "<style>body { margin: 0; font: 16px/20px sans-serif } p { margin: 0 }</style><p id=p>abcdef<b id=b>gh</b></p>";

    private const string Start =
        "p = document.getElementById('p'); b = document.getElementById('b'); t = p.firstChild;"
        + "function range(a, x, c, y) { let r = new Range(); r.setStart(a, x); r.setEnd(c, y); return r }"
        + "function show(name, ...ranges) { let h = new Highlight(...ranges); CSS.highlights.set(name, h); return h }";

    private readonly FakeNetwork _network = new();

    private NetworkPage Open(string styles = "", string body = Body, WebLimits? limits = null)
    {
        _network.Html(FrameSites.Top, $"<!doctype html><style>{styles}</style><body>{body}<script>{Start}</script>");
        NetworkPage page = _network.Page(limits: limits);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        return page;
    }

    private static string Value(NetworkPage page, string code)
    {
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            $"(() => {{ try {{ return String({code}) }} catch (e) {{ return e.name + ': ' + e.message }} }})()"
        );
        Assert.Null(result.Error);
        return result.Value.ToString();
    }

    // What a script left drawn: the fills, the lines, and the text that shows, each in its colour.
    private static string Drawn(NetworkPage page, string code)
    {
        page.Run(code);
        DisplayList frame = Assert.IsType<DisplayList>(page.View.Update());
        var drawn = new List<string>();
        DisplayRect? clip = null;
        foreach (DisplayItem item in frame.Items)
            switch (item)
            {
                case PushClipItem push:
                    clip = push.Bounds;
                    break;
                case PopItem:
                    clip = null;
                    break;
                case FillItem fill
                    when fill.Color is { R: 1, G: 1, B: 1 } || clip is { } shown && fill.Bounds.Right <= shown.X + 0.1f:
                    break;
                case FillItem fill:
                    drawn.Add($"[{Number(fill.Bounds.X)}+{Number(fill.Bounds.Width)} {Colour(fill.Color)}]");
                    break;
                case DecorationItem line:
                    drawn.Add($"({Number(line.Bounds.X)}+{Number(line.Bounds.Width)} {line.Style} {Colour(line.Color)})");
                    break;
                case TextRunItem run:
                    float x = run.X;
                    string text = "";
                    for (int i = 0; i < run.Text.Length; x += run.Advances[i++])
                        if (clip is not { } at || x >= at.X && x < at.Right)
                            text += run.Text[i];
                    string shadows = string.Concat(run.Shadows.Select(shadow => "~" + Colour(shadow.Color)));
                    drawn.Add($"{text}:{Colour(run.Color)}{shadows}");
                    break;
            }
        return string.Join(" ", drawn);

        static string Number(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);

        static string Colour(DisplayColor colour) =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"{colour.R * 255:0},{colour.G * 255:0},{colour.B * 255:0}{(colour.A < 1 ? $"/{colour.A:0.##}" : "")}"
            );
    }

    [Theory]
    [InlineData(
        "new ImageData(0, 1)",
        "IndexSizeError: Failed to construct 'ImageData': The source width is zero or not a number."
    )]
    [InlineData(
        "new ImageData(1, 0)",
        "IndexSizeError: Failed to construct 'ImageData': The source height is zero or not a number."
    )]
    [InlineData("new ImageData(1)", "TypeError: Failed to construct 'ImageData': 2 arguments required, but only 1 present.")]
    [InlineData(
        "(i = new ImageData(2, 3), [i.width, i.height, i.data.length, i.data.constructor.name, i.colorSpace, i.pixelFormat, i])",
        "2,3,24,Uint8ClampedArray,srgb,rgba-unorm8,[object ImageData]"
    )]
    [InlineData(
        "new ImageData(new Uint8ClampedArray(3), 1)",
        "InvalidStateError: Failed to construct 'ImageData': The input data length is not a multiple of 4."
    )]
    [InlineData(
        "new ImageData(new Uint8ClampedArray(0), 1)",
        "InvalidStateError: Failed to construct 'ImageData': The input data has zero elements."
    )]
    [InlineData(
        "new ImageData(new Uint8ClampedArray(12), 2)",
        "IndexSizeError: Failed to construct 'ImageData': The input data length is not a multiple of (4 * width)."
    )]
    [InlineData("(d = new Uint8ClampedArray(16), i = new ImageData(d, 2), [i.height, i.data === d])", "2,true")]
    [InlineData(
        "new ImageData(new Uint8ClampedArray(16), 2, 3)",
        "IndexSizeError: Failed to construct 'ImageData': The input data length is not equal to (4 * width * height)."
    )]
    [InlineData(
        "new ImageData(new Uint8ClampedArray(16), 0)",
        "IndexSizeError: Failed to construct 'ImageData': The source width is zero or not a number."
    )]
    [InlineData(
        "new ImageData(1, 1, { colorSpace: 'x' })",
        "TypeError: Failed to construct 'ImageData': Failed to read the 'colorSpace' property from 'ImageDataSettings': The provided value 'x' is not a valid enum value of type PredefinedColorSpace."
    )]
    [InlineData("new ImageData(1, 1, { colorSpace: 'display-p3' }).colorSpace", "display-p3")]
    [InlineData(
        "new ImageData(100000, 100000)",
        "IndexSizeError: Failed to construct 'ImageData': The requested image size exceeds the supported range."
    )]
    [InlineData(
        "new ImageData(-1, 1)",
        "IndexSizeError: Failed to construct 'ImageData': The requested image size exceeds the supported range."
    )]
    [InlineData("[new ImageData('2', '2').width, Object.keys(new ImageData(1, 1)), ImageData.length]", "2,data,2")]
    public void Image_data_is_made_of_a_size_or_of_bytes(string code, string expected)
    {
        using NetworkPage page = Open();

        Assert.Equal(expected, Value(page, code));
    }

    [Fact]
    public void The_bytes_of_image_data_count_for_the_memory_of_the_page()
    {
        using NetworkPage page = Open(
            limits: new WebLimits { Scripts = new ScriptLimits { MaxTaskAllocation = 32 * 1024 * 1024 } }
        );

        ScriptResult result = page.View.Dom!.Engine.Evaluate("new ImageData(4000, 4000)");

        Assert.Contains("allocated more than 32 MiB", result.Error!.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new StaticRange()", "TypeError: Failed to construct 'StaticRange': 1 argument required, but only 0 present.")]
    [InlineData(
        "new StaticRange({})",
        "TypeError: Failed to construct 'StaticRange': Failed to read the 'endContainer' property from 'StaticRangeInit': Required member is undefined."
    )]
    [InlineData(
        "new StaticRange({ startContainer: document.doctype, startOffset: 0, endContainer: p, endOffset: 0 })",
        "InvalidNodeTypeError: Failed to construct 'StaticRange': Neither startContainer nor endContainer can be a DocumentType or Attribute node."
    )]
    [InlineData(
        "(s = new StaticRange({ startContainer: t, startOffset: 9, endContainer: p, endOffset: 1 }), [s.startContainer === t, s.startOffset, s.endOffset, s.collapsed, s instanceof AbstractRange, s])",
        "true,9,1,false,true,[object StaticRange]"
    )]
    [InlineData("new AbstractRange()", "TypeError: Failed to construct 'AbstractRange': Illegal constructor")]
    [InlineData(
        "[Object.getPrototypeOf(Range.prototype) === AbstractRange.prototype, Object.getPrototypeOf(Range) === AbstractRange, Object.hasOwn(Range.prototype, 'startOffset')]",
        "true,true,false"
    )]
    public void A_static_range_keeps_the_ends_it_was_given(string code, string expected)
    {
        using NetworkPage page = Open();

        Assert.Equal(expected, Value(page, code));
    }

    [Theory]
    [InlineData("new Highlight(3)", "TypeError: Failed to construct 'Highlight': parameter 1 is not of type 'AbstractRange'.")]
    [InlineData(
        "(r = new Range(), h = new Highlight(r, r), [h.size, h.priority, h.type, h.has(r), h.add(r) === h, h.delete(r), h.size, h, Highlight.length])",
        "1,0,highlight,true,true,true,0,[object Highlight],0"
    )]
    [InlineData(
        "new Highlight().add({})",
        "TypeError: Failed to execute 'add' on 'Highlight': parameter 1 is not of type 'AbstractRange'."
    )]
    [InlineData(
        "(h = new Highlight(), h.type = 'spelling-error', h.type = 'other', h.priority = 2.7, [h.type, h.priority])",
        "spelling-error,2"
    )]
    [InlineData(
        "(h = new Highlight(r = new Range()), [[...h][0] === r, [...h.entries()][0].length, h[Symbol.iterator] === h.values, h.keys === h.values, h.values(), h.keys.name])",
        "true,2,true,false,[object Highlight Iterator],keys"
    )]
    [InlineData("[CSS.highlights, CSS.highlights === CSS.highlights, CSS.highlights.size]", "[object HighlightRegistry],true,0")]
    [InlineData("new HighlightRegistry()", "TypeError: Failed to construct 'HighlightRegistry': Illegal constructor")]
    [InlineData(
        "CSS.highlights.set('a', 1)",
        "TypeError: Failed to execute 'set' on 'HighlightRegistry': parameter 2 is not of type 'Highlight'."
    )]
    [InlineData(
        "(h = new Highlight(), g = CSS.highlights, [g.set('x', h) === g, g.get('x') === h, g.has('x'), g.get('q'), [...g].length, [...g.keys()], g.size, g.delete('x'), g.size, g.clear(), g[Symbol.iterator] === g.entries])",
        "true,true,true,,1,x,1,true,0,,true"
    )]
    [InlineData(
        "(d = Object.getOwnPropertyDescriptor(CSS, 'highlights'), [typeof d.get, typeof d.set, d.enumerable])",
        "function,undefined,true"
    )]
    public void Highlights_are_a_set_of_ranges_and_their_registry_is_a_map(string code, string expected)
    {
        using NetworkPage page = Open();

        Assert.Equal(expected, Value(page, code));
    }

    [Theory]
    [InlineData("#p", "::highlight(x)", "rgb(1, 2, 3)")]
    [InlineData("#p", "::highlight(y)", "rgb(0, 0, 0)")]
    [InlineData("#p", "::highlight(Y)", "rgb(9, 9, 9)")]
    [InlineData("#p", "::highlight(v)", "rgb(7, 7, 7)")]
    public void The_computed_style_of_a_highlight_is_that_of_its_name(string element, string highlight, string expected)
    {
        using NetworkPage page = Open(
            "#p::highlight(x) { color: rgb(1, 2, 3) } #p::highlight(Y) { color: rgb(9, 9, 9) }"
                + "#p { --c: rgb(7, 7, 7) } #p::highlight(v) { color: var(--c) }"
        );

        Assert.Equal(expected, Value(page, $"getComputedStyle(document.querySelector('{element}'), '{highlight}').color"));
    }

    [Theory]
    [InlineData("::highlight(x)", "true")]
    [InlineData("::highlight( x )", "true")]
    [InlineData("::highlight()", "false")]
    [InlineData("::highlight(a b)", "false")]
    [InlineData("::highlight(\"a\")", "false")]
    [InlineData("::highlight(x):hover", "false")]
    [InlineData("::highlight(x)::before", "false")]
    [InlineData("::highlight", "false")]
    public void The_selector_takes_one_name(string selector, string expected)
    {
        using NetworkPage page = Open();

        Assert.Equal(expected, Value(page, $"CSS.supports('selector({selector})')"));
    }

    // A character is 16 px wide.
    [Theory]
    [InlineData("show('x', range(t, 1, t, 3))", "[16+32 0,0,255] a:0,0,0 bc:255,0,0 def:0,0,0 gh:0,0,0")]
    [InlineData("show('none', range(t, 1, t, 3))", "abcdef:0,0,0 gh:0,0,0")]
    // Over both texts, by the elements around them, and with what the two ranges have in common once.
    [InlineData(
        "show('x', range(t, 4, b, 1), range(t, 5, t, 6))",
        "[64+32 0,0,255] abcd:0,0,0 ef:255,0,0 [96+32 0,0,255] gh:255,0,0"
    )]
    // What a highlight does not set is that of the one below, and the later one is on top.
    [InlineData(
        "show('x', range(t, 0, t, 2)); show('bold', range(t, 1, t, 3))",
        "[0+16 0,0,255] [16+16 0,255,0] [32+16 0,255,0] a:255,0,0 b:255,0,0 c:0,0,0 def:0,0,0 gh:0,0,0"
    )]
    [InlineData(
        "show('x', range(t, 0, t, 2)).priority = 1; show('bold', range(t, 0, t, 2))",
        "[0+32 0,0,255] ab:255,0,0 cdef:0,0,0 gh:0,0,0"
    )]
    [InlineData(
        "h = show('x', range(t, 0, t, 2)); show('bold', range(t, 0, t, 2)); CSS.highlights.set('x', h)",
        "[0+32 0,0,255] ab:255,0,0 cdef:0,0,0 gh:0,0,0"
    )]
    // Chrome does not draw a static range whose ends are out of order or out of the text.
    [InlineData(
        "show('x', new StaticRange({ startContainer: t, startOffset: 0, endContainer: t, endOffset: 1 }),"
            + "new StaticRange({ startContainer: t, startOffset: 3, endContainer: t, endOffset: 2 }),"
            + "new StaticRange({ startContainer: t, startOffset: 3, endContainer: t, endOffset: 9 }))",
        "[0+16 0,0,255] a:255,0,0 bcdef:0,0,0 gh:0,0,0"
    )]
    [InlineData(
        "show('x', range(document.createElement('i'), 0, document.createElement('i'), 0), new Range())",
        "abcdef:0,0,0 gh:0,0,0"
    )]
    [InlineData("show('line', range(t, 2, t, 4))", "(32+32 Wavy 0,128,0) ab:0,0,0 cd:0,0,0~0,0,255 ef:0,0,0 gh:0,0,0")]
    // The highlight of the element around, where an element has none.
    [InlineData("show('of', range(b, 0, b, 1))", "abcdef:0,0,0 gh:0,128,0")]
    public void Text_under_a_highlight_is_drawn_by_its_rules(string code, string expected)
    {
        using NetworkPage page = Open(
            "::highlight(x) { color: rgb(255, 0, 0); background-color: rgb(0, 0, 255) }"
                + "::highlight(bold) { background-color: rgb(0, 255, 0); font-weight: bold; margin: 9px }"
                + "::highlight(line) { text-decoration: wavy underline green; text-shadow: 1px 1px blue }"
                + "p::highlight(of) { color: green }"
        );

        Assert.Equal(expected, Drawn(page, code));
    }

    [Fact]
    public void What_changes_a_highlight_draws_it_anew()
    {
        using NetworkPage page = Open("::highlight(x) { color: rgb(255, 0, 0) }");

        Assert.Equal("a:255,0,0 bcdef:0,0,0 gh:0,0,0", Drawn(page, "r = range(t, 0, t, 1); h = show('x', r)"));
        Assert.Equal("ab:255,0,0 cdef:0,0,0 gh:0,0,0", Drawn(page, "r.setEnd(t, 2)"));
        Assert.Equal("ab:255,0,0 cdef:0,0,0 g:255,0,0 h:0,0,0", Drawn(page, "h.add(range(b.firstChild, 0, b.firstChild, 1))"));
        Assert.Equal("abcdef:0,0,0 gh:0,0,0", Drawn(page, "h.clear()"));
        Assert.Equal("ab:255,0,0 cdef:0,0,0 gh:0,0,0", Drawn(page, "h.add(r)"));
        Assert.Equal(
            "ab:0,0,255 cdef:0,0,0 gh:0,0,0",
            Drawn(page, "document.styleSheets[0].insertRule('p::highlight(x) { color: blue }', 1)")
        );
        Assert.Equal("abcdef:0,0,0 gh:0,0,0", Drawn(page, "CSS.highlights.delete('x')"));
    }

    [Fact]
    public void A_selection_is_drawn_over_a_highlight()
    {
        using NetworkPage page = Open(
            "::highlight(x) { background-color: rgb(0, 0, 255); color: green } ::selection { background-color: rgb(255, 0, 0) }"
        );

        Assert.Equal(
            "[0+48 0,0,255] [16+16 255,0,0] abc:0,128,0 def:0,0,0 gh:0,0,0",
            Drawn(page, "show('x', range(t, 0, t, 3)); getSelection().addRange(range(t, 1, t, 2))")
        );
    }

    // Each letter in a colour of its own, in one long line.
    [Fact]
    public void Many_highlights_over_a_long_line_draw_within_bounds()
    {
        using NetworkPage page = Open(
            string.Concat(
                Enumerable.Range(0, 64).Select(i => $"::highlight(h{i}) {{ color: rgb({i}, 0, 0); text-shadow: 1px 1px red }}")
            ),
            $"<p id=p style='white-space: pre'>{new string('a', 20_000)}</p><b id=b></b>"
        );

        page.Run(
            "for (let i = 0; i < 64; i++) { let h = new Highlight(); for (let n = i; n < 20000; n += 64) h.add(range(t, n, t, n + 1));"
                + "CSS.highlights.set('h' + i, h) }"
        );
        DisplayList frame = Assert.IsType<DisplayList>(page.View.Update());

        Assert.Equal(20_000, frame.Items.OfType<TextRunItem>().Count(run => run.Text.Length < 100));
    }

    [Fact]
    public void Highlights_that_all_lie_over_one_text_leave_the_page_with_a_frame()
    {
        using NetworkPage page = Open(
            string.Concat(
                Enumerable
                    .Range(0, 300)
                    .Select(i => $"::highlight(h{i}) {{ text-shadow: 1px 1px red; text-decoration: underline }}")
            ),
            $"<p id=p style='white-space: pre'>{new string('a', 3000)}</p><b id=b></b>"
        );

        page.Run(
            "r = []; for (let n = 0; n < 3000; n++) r.push(range(t, n, t, n + 1));"
                + "for (let i = 0; i < 300; i++) CSS.highlights.set('h' + i, new Highlight(...r.filter((_, n) => n % 300 <= i)))"
        );

        Assert.True(Assert.IsType<DisplayList>(page.View.Update()).Items.Count < 1_000_000);
    }

    // What a frame holds of them does not grow with the names that one set of ranges has.
    [Fact]
    public void One_highlight_under_many_names_is_held_to_what_a_frame_has_room_for()
    {
        using NetworkPage page = Open("::highlight(h0) { color: red }", $"<p id=p>{new string('a', 5000)}</p><b id=b></b>");
        page.Run(
            "h = new Highlight(); for (let n = 0; n < 5000; n += 2) h.add(range(t, n, t, n + 1)); CSS.highlights.set('h0', h)"
        );
        Assert.NotNull(page.View.Update());
        page.Run("for (let i = 1; i < 2000; i++) CSS.highlights.set('h' + i, h)");

        long before = GC.GetAllocatedBytesForCurrentThread();
        DisplayList frame = Assert.IsType<DisplayList>(page.View.Update());

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 60_000_000);
        Assert.Contains(frame.Items.OfType<TextRunItem>(), run => run.Color.R == 1);
    }

    // A line of text under highlights is looked at near each of them, not from end to end every time.
    [Fact]
    public void Lines_under_many_parts_of_a_long_text_cost_what_the_parts_do()
    {
        using NetworkPage page = Open(
            "::highlight(h) { color: red; text-decoration: underline }",
            $"<p id=p style='white-space: pre'>{string.Concat(Enumerable.Repeat("a\u4E00", 10_000))}</p><b id=b></b>"
        );
        page.Run(
            "h = new Highlight(); for (let n = 0; n < 20000; n += 4) h.add(range(t, n, t, n + 1)); CSS.highlights.set('h', h)"
        );
        long before = GC.GetAllocatedBytesForCurrentThread();
        DisplayList frame = Assert.IsType<DisplayList>(page.View.Update());

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 60_000_000);
        Assert.Equal(5_000, frame.Items.OfType<DecorationItem>().Count());
    }
}
