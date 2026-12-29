using System.Globalization;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

// The boxes of small flex, grid, block and positioned containers against Chrome 159's, which tools/webview/measured.mjs
// writes in 1/64 device pixels, the unit both lay out in.
[Trait("Category", "Webview")]
public sealed class MeasuredBoxesTests
{
    [Theory]
    [InlineData("sizes", "1")]
    [InlineData("alignment", "1")]
    [InlineData("alignment", "1.25")]
    [InlineData("alignment", "1.5")]
    [InlineData("static-positions", "1")]
    [InlineData("static-positions", "1.25")]
    [InlineData("static-positions", "1.5")]
    public void Boxes_are_Chromes_within_a_layout_unit(string file, string scale)
    {
        string[] lines = File.ReadAllLines(RepositoryFiles.Path($"tests/assets/verification/webview/measured/{file}.txt"));
        string[] cases = [.. lines.Skip(1).Where(line => line[0] != '@')];
        string mark = $"@{scale} ";
        string[] expected = [.. lines.Where(line => line.StartsWith(mark, StringComparison.Ordinal))];
        Assert.Equal(cases.Length, expected.Length);
        double ratio = double.Parse(scale, CultureInfo.InvariantCulture);
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            string.Join('\n', cases.Prepend(lines[0])),
            1300,
            900,
            devicePixelRatio: ratio,
            images: NaturalSize
        );
        HtmlElement[] containers = [.. Boxes(document).Where(e => e.GetAttributeValue("class") == "c")];
        Assert.Equal(cases.Length, containers.Length);

        var wrong = new List<string>();
        for (int i = 0; i < cases.Length; i++)
        {
            LayoutRect origin = layout.BorderBox(containers[i])!.Value;
            int[][] ours =
            [
                .. Boxes(containers[i]).Prepend(containers[i]).Select(e => Units(layout.BorderBox(e)!.Value, origin, ratio)),
            ];
            int[][] chrome =
            [
                .. expected[i]
                    [mark.Length..]
                    .Split("; ")
                    .Select(b => b.Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray()),
            ];
            if (ours.Length != chrome.Length || ours.Zip(chrome).Any(pair => Differ(pair.First, pair.Second)))
                wrong.Add($"{cases[i]}\n  Chrome {Text(chrome)}\n  ours   {Text(ours)}");
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {cases.Length} differ:\n{string.Join('\n', wrong.Take(10))}");
    }

    private static IEnumerable<HtmlElement> Boxes(HtmlNode root) =>
        root.Descendants().OfType<HtmlElement>().Where(e => e.LocalName is "div" or "i" or "img");

    private static int[] Units(LayoutRect box, LayoutRect origin, double ratio) =>
        [.. new[] { box.X - origin.X, box.Y - origin.Y, box.Width, box.Height }.Select(v => (int)Math.Round(v * 64 * ratio))];

    private static bool Differ(int[] one, int[] other) => one.Zip(other).Any(pair => Math.Abs(pair.First - pair.Second) > 1);

    private static string Text(int[][] boxes) => string.Join("; ", boxes.Select(box => string.Join(' ', box)));

    // WxH.png is that large.
    private static ImageSize? NaturalSize(HtmlElement image)
    {
        string[] size = Path.GetFileNameWithoutExtension(image.GetAttributeValue("src")!).Split('x');
        return new(int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture));
    }
}
