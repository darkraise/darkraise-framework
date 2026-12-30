using System.Numerics;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Text.Html.Core;

namespace Darkraise.AotTests.Modules;

internal static class LayoutChecks
{
    private const string Page = """
        <!DOCTYPE html><html><head><style>
          body { margin: 0; font-size: 20px; }
          #a { width: 100px; margin: 10px auto 20px; padding: 5px; }
          #b { margin-top: 15px; width: 40px; }
          #c { display: inline-block; width: 30px; height: 30px; }
          #r { position: relative; width: 200px; height: 100px; }
          #p { position: absolute; right: 10px; bottom: 10px; width: 20px; height: 20px; }
          #i { width: 32px; }
          #s { height: 50px; overflow: auto; }
          #t { position: sticky; top: 0; height: 10px; }
          #u { height: 200px; }
          #f { display: flex; width: 300px; gap: 10px; align-items: center; }
          #f1 { flex: 1; order: 2; }
          #f2 { width: 50px; height: 40px; }
          #g { display: grid; width: 300px; grid-template-columns: 100px 1fr; grid-template-areas: "a b"; column-gap: 10px; justify-items: center; }
          #g1 { grid-area: b; width: 40px; height: 20px; }
          #g2 { width: 30px; height: 20px; }
          #g3 { grid-column: 1 / -1; height: 10px; justify-self: stretch; }
        </style></head><body><div id=a>AAA</div><div id=b>A A A A A A</div><p>A <span id=c></span> A</p>
        <div id=r><div id=p></div></div><img id=i><ul><li id=l>A</li></ul>
        <div id=s><div id=t></div><div id=u></div></div>
        <div id=f><div id=f1>A</div><div id=f2></div></div>
        <div id=g><div id=g1></div><div id=g2></div><div id=g3></div></div></body></html>
        """;

    private const string PaintPage = """
        <!DOCTYPE html><html><head><style>
          body { margin: 0; font-size: 20px; }
          #n { position: absolute; z-index: -1; width: 50px; height: 50px; background: red; }
          #o { opacity: 0.5; height: 40px; background: linear-gradient(to right, red, blue); }
          #t { width: 20px; height: 20px; transform: translate(100px, 0); background: green; }
          #z { position: absolute; z-index: 1; top: 0; left: 0; width: 10px; height: 10px; }
        </style></head><body><div id=z></div><div id=n></div><div id=o>A</div><div id=t></div></body></html>
        """;

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Layout/Text", "The font file measurer and the simple line breaker measure and break text", Text));
        checks.Add(
            new(
                "Layout",
                "Blocks lay out with auto margins and collapsing, lines wrap, inline blocks sit on lines, absolute boxes,"
                    + " images and list markers are placed, a scroll container scrolls and holds its sticky box, flex items grow,"
                    + " follow their order and centre, grid items take their areas and align in them, table cells take their"
                    + " columns and rows",
                Blocks
            )
        );
        checks.Add(
            new(
                "Layout/Painting",
                "A page paints in stacking order with opacity and transform groups, rasterizes its gradient and hit-tests",
                Painting
            )
        );
    }

    private static FontFileTextMeasurer Measurer() => new(FontFile.Load(FontSamples.TrueType).Faces[0]);

    private static void Text(CheckContext context)
    {
        FontFileTextMeasurer measurer = Measurer();
        FontHandle font = measurer.ResolveFont(new FontQuery(["sans-serif"], 20));
        float[] offsets = new float[4];
        measurer.MeasureRun(font, "AAA", offsets, out FontLineMetrics metrics);
        context.Require(
            offsets[1] > 0 && Math.Abs(offsets[3] - 3 * offsets[1]) < 1e-3,
            $"offsets [{string.Join(", ", offsets)}]"
        );
        context.Require(metrics.Ascent > 0 && metrics.Descent > 0, $"ascent {metrics.Ascent}, descent {metrics.Descent}");

        var breaks = new LineBreakKind[11];
        SimpleLineBreaker.Instance.FindBreaks("ab cd-ef\n\u4E2D\u6587", breaks);
        context.Require(
            breaks[2] == LineBreakKind.Allowed
                && breaks[5] == LineBreakKind.Allowed
                && breaks[8] == LineBreakKind.Mandatory
                && breaks[9] == LineBreakKind.Allowed
                && breaks[0] == LineBreakKind.None,
            $"breaks [{string.Join(", ", breaks)}]"
        );
    }

    private static void Blocks(CheckContext context)
    {
        HtmlDocument document = HtmlDocument.Parse(Page);
        using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = 400, ViewportHeight = 300 });
        DocumentLayout layout = DocumentLayout.Run(
            document,
            styles,
            Measurer(),
            SimpleLineBreaker.Instance,
            400,
            300,
            element => element.Id == "i" ? new ImageSize(64, 32) : null
        );
        LayoutRect a = layout.BorderBox(document.GetElementById("a")!) ?? default;
        LayoutRect b = layout.BorderBox(document.GetElementById("b")!) ?? default;
        LayoutRect c = layout.BorderBox(document.GetElementById("c")!) ?? default;
        context.Require(a.Width == 110 && a.X == 145 && a.Y == 10, $"#a at {a}");
        context.Require(
            Math.Abs(b.Y - (a.Bottom + 20)) < 0.01,
            $"#b at {b}, #a ends at {a.Bottom}: margins did not collapse to 20"
        );
        context.Require(layout.LineCount(document.GetElementById("b")!) > 1, "#b's text did not wrap");
        context.Require(c.Width == 30 && c.Height == 30 && c.Y > b.Bottom, $"#c at {c}");

        LayoutRect r = layout.BorderBox(document.GetElementById("r")!) ?? default;
        LayoutRect p = layout.BorderBox(document.GetElementById("p")!) ?? default;
        context.Require(p.X == r.X + 170 && p.Y == r.Y + 70, $"#p at {p} in #r at {r}");
        LayoutRect i = layout.BorderBox(document.GetElementById("i")!) ?? default;
        context.Require(i.Width == 32 && i.Height == 16, $"#i at {i}: the 64x32 image did not keep its ratio");
        LayoutBox? item = Find(layout.Root, document.GetElementById("l")!);
        context.Require(item?.Marker is { X: < 0, Width: > 0 }, "#l has no outside marker before its content");

        LayoutRect f = layout.BorderBox(document.GetElementById("f")!) ?? default;
        LayoutRect f1 = layout.BorderBox(document.GetElementById("f1")!) ?? default;
        LayoutRect f2 = layout.BorderBox(document.GetElementById("f2")!) ?? default;
        context.Require(f2.X == f.X && f2.Width == 50 && f.Height == 40, $"#f2 at {f2} in #f at {f}");
        context.Require(
            f1.X == f.X + 60 && f1.Width == 240 && Math.Abs(f1.Y - (f.Y + (40 - f1.Height) / 2)) < 0.01,
            $"#f1 at {f1} in #f at {f}: it did not grow after #f2 and centre"
        );

        LayoutRect g = layout.BorderBox(document.GetElementById("g")!) ?? default;
        LayoutRect g1 = layout.BorderBox(document.GetElementById("g1")!) ?? default;
        LayoutRect g2 = layout.BorderBox(document.GetElementById("g2")!) ?? default;
        LayoutRect g3 = layout.BorderBox(document.GetElementById("g3")!) ?? default;
        context.Require(g1.X == g.X + 185 && g1.Y == g.Y, $"#g1 at {g1} in #g at {g}: not centred in area b");
        context.Require(g2.X == g.X + 35 && g2.Y == g.Y, $"#g2 at {g2} in #g at {g}: not auto-placed in the first column");
        context.Require(
            g3.Y == g.Y + 20 && g3.Width == 300 && g.Height == 30,
            $"#g3 at {g3} in #g at {g}: not stretched across the second row"
        );

        HtmlElement scroller = document.GetElementById("s")!;
        LayoutRect u = layout.BorderBox(document.GetElementById("u")!) ?? default;
        context.Require(layout.ScrollTo(scroller, 0, 100), "#s is not a scroll container");
        LayoutRect s = layout.BorderBox(scroller) ?? default;
        LayoutRect t = layout.BorderBox(document.GetElementById("t")!) ?? default;
        LayoutRect scrolled = layout.BorderBox(document.GetElementById("u")!) ?? default;
        context.Require(Math.Abs(scrolled.Y - (u.Y - 100)) < 0.01, $"#u at {scrolled}, before the scroll at {u}");
        context.Require(t.Y == s.Y, $"sticky #t at {t} did not stay at the top of #s at {s}");

        HtmlDocument tables = HtmlDocument.Parse(
            "<body style='margin:0'><table style='border-spacing:0'><tr><td id=a rowspan=2 style='padding:0;width:50px'>a</td>"
                + "<td id=b style='padding:0;width:30px;height:20px'></td></tr><tr><td id=c style='padding:0;height:20px'></td></tr>"
                + "</table>"
        );
        using var tableStyles = new StyleEngine(tables, new CssMedia { ViewportWidth = 400, ViewportHeight = 300 });
        DocumentLayout table = DocumentLayout.Run(tables, tableStyles, Measurer(), SimpleLineBreaker.Instance, 400, 300);
        LayoutRect ta = table.BorderBox(tables.GetElementById("a")!) ?? default;
        LayoutRect tb = table.BorderBox(tables.GetElementById("b")!) ?? default;
        LayoutRect tc = table.BorderBox(tables.GetElementById("c")!) ?? default;
        context.Require(
            tb.X == ta.X + 50 && tc.X == tb.X && tc.Y == tb.Y + 20 && ta.Height == 40 && tc.Width == 30,
            $"cells #a {ta}, #b {tb}, #c {tc}: not in their columns and rows"
        );
    }

    private static void Painting(CheckContext context)
    {
        HtmlDocument document = HtmlDocument.Parse(PaintPage);
        using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = 400, ViewportHeight = 300 });
        DisplayList list = DocumentLayout.Run(document, styles, Measurer(), SimpleLineBreaker.Instance, 400, 300).Paint();
        string?[] fills = [.. list.Items.OfType<FillItem>().Select(fill => fill.Element?.Id)];
        context.Require(fills is [null, "n", "t"], $"fills in order [{string.Join(", ", fills)}]");
        int depth = 0;
        foreach (DisplayItem item in list.Items)
            depth += item switch
            {
                PushOpacityItem or PushTransformItem or PushClipItem or PushScrollItem => 1,
                PopItem => -1,
                _ => 0,
            };
        context.Require(depth == 0, $"{depth} groups left open");
        context.Require(list.Items.OfType<PushOpacityItem>().Any(o => o.Opacity == 0.5f), "no opacity group");
        PushTransformItem? transform = list.Items.OfType<PushTransformItem>().FirstOrDefault();
        context.Require(
            transform is not null && Vector2.Transform(Vector2.Zero, transform.Transform) == new Vector2(100, 0),
            "#t is not translated by 100px"
        );
        context.Require(list.Items.OfType<TextRunItem>().Any(run => run.Text == "A"), "no text run for #o");
        GradientItem? gradient = list.Items.OfType<GradientItem>().FirstOrDefault();
        context.Require(gradient is not null, "#o has no gradient layer");
        GradientRaster strip = GradientRasterizer.RasterizeStrip(gradient!.Gradient, 2);
        context.Require(
            strip.Pixels[2] > strip.Pixels[0] && strip.Pixels[4] > strip.Pixels[6],
            $"strip [{string.Join(", ", strip.Pixels)}] does not run from red to blue"
        );
        context.Require(list.HitTest(5, 5)?.Id == "z", $"hit {list.HitTest(5, 5)?.Id} at (5, 5)");
        context.Require(list.HitTest(110, 50)?.Id == "t", $"hit {list.HitTest(110, 50)?.Id} at (110, 50)");
    }

    private static LayoutBox? Find(LayoutBox? box, HtmlElement element)
    {
        if (box is null || ReferenceEquals(box.Element, element))
            return box;
        foreach (LayoutBox child in box.Children)
            if (Find(child, element) is { } found)
                return found;
        return null;
    }
}
