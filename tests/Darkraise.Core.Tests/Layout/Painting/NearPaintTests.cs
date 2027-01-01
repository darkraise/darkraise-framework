using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout.Restyling;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

// What is painted for a window shows and answers in it what all of the document would.
[Trait("Category", "Webview")]
public sealed class NearPaintTests
{
    private const float Width = 400;
    private const float Height = 300;

    private const string Part = """
        <p id=p{0} class=lines>some words that take a few lines <b id=b{0} class=lines>bold words and more of them</b> here</p>
        <div id=s{0} class=scroll><p>one</p><p id=q{0} class=lines>two</p><p>three</p><p>four</p></div>
        <div id=t{0} class=turned><span id=u{0}>far to the side</span></div>
        <div id=o{0} class=up><span id=v{0} class=lines>up</span></div>
        <div id=w{0} class=shade>shade</div><div id=x{0} class=faint><i id=y{0}>faint</i></div>
        <div id=g{0} class=blur><i id=h{0}>blurred</i></div><input id=f{0} value=text>
        <div id=z{0} class=gap></div>
        """;

    private const string Sheet = """
        <!DOCTYPE html><style>body { margin: 0; font: 16px WebBox } .lines { border: 1px solid; background: rgb(1, 2, 3); text-decoration: underline }
        .scroll { overflow: auto; height: 40px } .turned { transform: translate(0, -900px) rotate(3deg) }
        .up { position: absolute; top: 5px; left: 900px } .shade { box-shadow: 0 -2000px 3px red; text-shadow: 0 -1500px blue }
        .faint { opacity: .5; position: relative; z-index: -1 } .blur { filter: blur(2px) } .gap { height: 600px }</style>
        """;

    private static DocumentLayout Load() =>
        WebUnitLayout
            .Load(Sheet + string.Concat(Enumerable.Range(0, 9).Select(i => Part.Replace("{0}", $"{i}"))), Width, Height)
            .Layout;

    private static List<string> Texts(DisplayList list) => [.. list.Items.OfType<TextRunItem>().Select(run => run.Text)];

    [Fact]
    public void The_window_answers_as_all_of_the_document_does()
    {
        DocumentLayout layout = Load();
        for (float y = 0; y < 6000; y += 431)
        {
            layout.ScrollTo(null, 0, y);
            DisplayList whole = layout.Paint();
            DisplayList near = layout.Paint(whole: false);
            for (float top = 1; top < Height; top += 7)
            for (float left = 1; left < Width; left += 13)
                Assert.Equal(whole.HitTest(left, top)?.Id, near.HitTest(left, top)?.Id);
        }
    }

    // In the same order, without what lies further than a window away.
    [Fact]
    public void Only_what_is_far_from_the_window_is_left_out()
    {
        DocumentLayout layout = Load();
        bool isLess = false;
        for (float y = 0; y < 6000; y += 431)
        {
            layout.ScrollTo(null, 0, y);
            List<string> whole = [.. Lines(layout.Paint())];
            List<string> near = [.. Lines(layout.Paint(whole: false))];
            int at = 0;
            foreach (string line in whole)
                if (at < near.Count && near[at] == line)
                    at++;
                else
                    Assert.StartsWith("far", line);
            Assert.Equal(near.Count, at);
            isLess |= near.Count < whole.Count * 2 / 3;
        }
        Assert.True(isLess);

        static IEnumerable<string> Lines(DisplayList list) =>
            list.Items.Zip(DisplayDump.Of(list).Skip(1), (item, line) => (IsFar(item) ? "far " : "near ") + line);

        static bool IsFar(DisplayItem item) =>
            item switch
            {
                TextRunItem run => run.LineBottom < -Height
                    || run.LineTop > 2 * Height
                    || run.X > 2 * Width
                    || run.X + run.Width < -Width,
                FillItem fill => IsOut(fill.Bounds),
                BorderItem border => IsOut(border.Bounds),
                DecorationItem line => IsOut(line.Bounds),
                _ => false,
            };

        static bool IsOut(DisplayRect bounds) =>
            bounds.Bottom < -Height + 30 || bounds.Y > 2 * Height - 30 || bounds.X > 2 * Width || bounds.Right < -Width;
    }

    [Theory]
    [InlineData("transform: translateY(-3000px)", true)]
    [InlineData("text-shadow: 0 -3000px red", true)]
    [InlineData("filter: blur(1px)", true)]
    [InlineData("", false)]
    public void What_is_drawn_elsewhere_than_it_lies_is_painted(string style, bool isPainted)
    {
        DocumentLayout layout = WebUnitLayout
            .Load(
                string.Create(CultureInfo.InvariantCulture, $"<div style='height: 3000px'></div><p style='{style}'>far"),
                Width,
                Height
            )
            .Layout;
        Assert.Equal(["far"], Texts(layout.Paint()));
        Assert.Equal(isPainted ? ["far"] : [], Texts(layout.Paint(whole: false)));
    }
}
