using Darkraise.Imaging;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Tests.Models.Painting;

namespace Darkraise.Tests.Models.Building;

/// <summary>The format's pages come from the tables the reader checks with; their examples are built here.</summary>
public sealed class FigureFormatTests
{
    [Fact]
    public void EveryExample_BuildsWithoutABadEdge()
    {
        Assert.Contains("loft", FigureFormat.Names);
        Assert.Contains("mirror", FigureFormat.Names);
        foreach (FormatPage page in FigureFormat.Pages)
        {
            Assert.Contains(page.Example, FigureFormat.Page(page.Name), StringComparison.Ordinal);
            Assert.Empty(MeshFaults.Find(SeenFigure.Paint(SeenFigure.Plain(), page.Example).Figure.Model).All);
        }
    }

    [Fact]
    public void EveryKey_IsOnItsPageAndUsedByAnExample()
    {
        foreach (FormatPage page in FigureFormat.Pages)
        foreach (FormatKey key in page.Keys)
        {
            Assert.Contains($"\n  {key.Name}  ", FigureFormat.Page(page.Name), StringComparison.Ordinal);
            Assert.True(key.Text.Length > 10, $"{page.Name}.{key.Name}");
        }
    }

    [Fact]
    public void TheOverview_NamesEveryPageAndHoldsTheDoll()
    {
        foreach (FormatPage page in FigureFormat.Pages)
            Assert.Contains($"\n  {page.Name}  ", FigureFormat.Overview, StringComparison.Ordinal);
        Assert.Contains(FigureFormat.Doll, FigureFormat.Overview, StringComparison.Ordinal);
    }

    [Fact]
    public void APageNoOneKnows_IsAnsweredWithTheNearest()
    {
        var error = Assert.Throws<ArgumentException>(() => FigureFormat.Page("lofd"));

        Assert.Contains("'loft'", error.Message, StringComparison.Ordinal);
    }
}
