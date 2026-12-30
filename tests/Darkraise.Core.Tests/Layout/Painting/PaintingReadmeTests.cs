using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class PaintingReadmeTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Layout/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Painting");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];
        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Layout/Painting/PaintingReadmeTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:painting");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.Equal([.. source[(start + 1)..end].Select(line => line.Trim())], sample);
    }

    [Fact]
    public void ReadmePaintingSample()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=a style='opacity:0.5;background:red;height:20px'></div>"
                + "<div style='height:20px;background:linear-gradient(red, blue)'></div></body>"
        );
        // README:painting
        var open = new Stack<DisplayItem>();
        var fills = new List<(DisplayRect Bounds, DisplayColor Color, int Depth)>();
        foreach (DisplayItem item in list.Items)
        {
            switch (item)
            {
                case PushClipItem or PushTextClipItem or PushScrollItem or PushOpacityItem or PushTransformItem:
                    open.Push(item);
                    break;
                case PopItem:
                    open.Pop();
                    break;
                case FillItem fill:
                    fills.Add((fill.Bounds, fill.Color, open.Count));
                    break;
                case GradientItem gradient when gradient.Gradient.Kind == GradientKind.Linear:
                    GradientRaster strip = GradientRasterizer.RasterizeStrip(gradient.Gradient, 64);
                    break;
            }
        }
        HtmlElement? target = list.HitTest(10, 10);
        // README:end

        Assert.Empty(open);
        Assert.Equal(2, fills.Count);
        Assert.Equal((new DisplayRect(0, 0, 1280, 20), new DisplayColor(1, 0, 0, 1), 1), fills[1]);
        Assert.Equal("a", target?.Id);
    }
}
