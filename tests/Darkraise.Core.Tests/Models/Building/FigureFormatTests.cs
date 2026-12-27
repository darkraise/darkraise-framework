using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rigging;
using Darkraise.Tests.Models.Painting;
using Darkraise.Tests.Models.Rigging;

namespace Darkraise.Tests.Models.Building;

/// <summary>The format's pages come from the tables the reader checks with; their examples are built here.</summary>
public sealed class FigureFormatTests
{
    [Fact]
    public void EveryExample_BuildsWithoutABadEdge()
    {
        Assert.Contains("loft", FigureFormat.Names);
        Assert.Contains("mirror", FigureFormat.Names);
        foreach (FormatPage page in FigureFormat.Pages.Except(FigureFormat.Topics))
        {
            Assert.Contains(page.Example, FigureFormat.Page(page.Name), StringComparison.Ordinal);
            Assert.Empty(MeshFaults.Find(SeenFigure.Paint(SeenFigure.Plain(), page.Example).Figure.Model).All);
        }
    }

    [Fact]
    public void TheExamplesOfTheBones_MakeARiggedFigureTogether()
    {
        (FormatPage rig, FormatPage bones) = (RigSpec.Page, PartBones.Page);
        string text = $$"""{ "dlender": 1, {{Figures.Views}}, {{rig.Example}}, "parts": [ {{bones.Example}} ] }""";

        RiggedFigure figure = new(Figures.Read(text));

        Assert.Contains(rig.Example, FigureFormat.Page("rig"), StringComparison.Ordinal);
        Assert.Contains(bones.Example, FigureFormat.Page("bones"), StringComparison.Ordinal);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.Equal(["hips"], figure.WeightsAt("leg.L", 9, 0, 116).Keys);
        Assert.Equal(["thigh.L"], figure.WeightsAt("leg.L", 10, -6, 144).Keys);
        Assert.Equal(["shin.R"], figure.WeightsAt("leg.R", -10, 3, 196).Keys);
    }

    [Fact]
    public void TheExampleOfTheWalk_LetsAFigureWalk()
    {
        FormatPage walk = WalkSpec.Page;
        FigureFile file = Figures.Read(WalkingDoll.With(WalkingDoll.Bones, walk.Example));

        BuiltFigure figure = WalkClip.Make(file, FigureRig.Bind(file, FigureBuilder.Build(file)));

        Assert.Contains(walk.Example, FigureFormat.Page("walk"), StringComparison.Ordinal);
        Assert.Single(figure.Model.Animations);
    }

    [Fact]
    public void EveryKey_IsOnItsPageAndUsedByAnExample()
    {
        foreach (FormatPage page in FigureFormat.Pages)
        foreach (FormatKey key in page.Keys.Concat(page.Inner))
        {
            Assert.Contains($"\n  {key.Name}  ", FigureFormat.Page(page.Name), StringComparison.Ordinal);
            Assert.True(key.Text.Length > 10, $"{page.Name}.{key.Name}");
        }
    }

    [Fact]
    public void ThePageOfTheViews_HasTheKeysTheReaderKnows()
    {
        FormatPage views = ViewsPage.Page;

        Assert.Contains("views", FigureFormat.Names);
        Assert.Equal([.. ReferenceSet.Keys, "front"], views.Keys.Select(key => key.Name));
        Assert.Equal(ReferenceSet.ViewKeys, views.Inner.Select(key => key.Name));
    }

    [Fact]
    public void TheExampleOfTheViews_IsRead()
    {
        byte[] file = Encoding.UTF8.GetBytes($"{{ {ViewsPage.Page.Example} }}");
        byte[] picture = SeenFigure.Plain().Png();

        ReferenceSet views = ReferenceSet.Read(file, _ => ByteSource.FromMemory(picture));

        Assert.Contains(ViewsPage.Page.Example, FigureFormat.Page("views"), StringComparison.Ordinal);
        Assert.Equal(["front", "left", "half left"], views.Views.Select(view => view.Name));
        Assert.Contains(views.Views, view => view.LeaveOut.Count > 0);
        Assert.Contains(views.Views, view => view.Fill.Count > 0 && view.Cut.Count > 0);
    }

    [Fact]
    public void WhatFiguresHaveTaught_StandsOnThePageAndOnlyThere()
    {
        string overview = InOneLine(FigureFormat.Overview);
        FormatPage[] pages = [.. FigureFormat.Pages.Where(page => page.Advice.Count > 0)];

        Assert.Contains(HairShape.Kind.Page, pages);
        foreach (FormatPage page in pages)
        foreach (string advice in page.Advice)
        {
            Assert.Contains("- " + advice, InOneLine(FigureFormat.Page(page.Name)), StringComparison.Ordinal);
            Assert.DoesNotContain(advice, overview, StringComparison.Ordinal);
        }

        Assert.All(FigureFormat.Advice, advice => Assert.Contains("- " + advice, overview, StringComparison.Ordinal));

        static string InOneLine(string text) =>
            string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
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
