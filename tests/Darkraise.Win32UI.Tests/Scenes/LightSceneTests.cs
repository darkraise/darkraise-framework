namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class LightSceneTests
{
    public LightSceneTests() => ThemeManager.Initialize();

    [Fact]
    public void ListScroll_Is2000RowsThatAllExist()
    {
        var built = ListScrollScene.Build();

        var viewer = Assert.IsType<ScrollViewer>(built.Root);
        var list = Assert.IsType<Panel>(Assert.Single(viewer.Children));
        Assert.Equal(2000, list.Children.Count);
        Assert.All(
            list.Children,
            child =>
            {
                var row = Assert.IsType<Panel>(child);
                Assert.Equal(3, row.Children.Count);
                Assert.IsType<Icon>(row.Children[0]);
                Assert.IsType<Label>(row.Children[1]);
                Assert.IsType<Label>(row.Children[2]);
            }
        );
        Assert.Equal(8002, SceneTree.Count(built.Root));

        var entry = Assert.Single(SceneCatalog.All, scene => scene.Id == "list-scroll");
        Assert.Equal(200, entry.Frames);
    }

    [Fact]
    public void ListScrollStep_Scrolls120Pixels_AndWrapsToZero()
    {
        var built = ListScrollScene.Build();
        var viewer = (ScrollViewer)built.Root;
        var window = new Window();
        window.Add(viewer);
        window.ArrangeForHostTest(960, 640);

        built.Step(0);
        Assert.Equal(120, viewer.ScrollY);

        built.Step(1);
        Assert.Equal(240, viewer.ScrollY);

        viewer.ScrollTo(viewer.MaxScrollY);
        Assert.True(viewer.ScrollY > 240, $"the list scrolls only to {viewer.ScrollY}");

        built.Step(2);
        Assert.Equal(0, viewer.ScrollY);
    }

    [Fact]
    public void Animation_Holds60AnimatedControls()
    {
        var built = AnimationScene.Build();
        var controls = Walk(built.Root).ToList();

        Assert.Equal(24, controls.OfType<Spinner>().Count());
        var bars = controls.OfType<ProgressBar>().ToList();
        Assert.Equal(24, bars.Count);
        Assert.All(bars, bar => Assert.True(bar.IsIndeterminate));
        Assert.Equal(12, controls.OfType<Skeleton>().Count());
        Assert.True(built.ActionIsAdvance);

        var entry = Assert.Single(SceneCatalog.All, scene => scene.Id == "animation");
        Assert.Equal(200, entry.Frames);
    }

    [Theory]
    [InlineData("cards-50")]
    [InlineData("list-scroll")]
    [InlineData("animation")]
    public void LightScenes_BuildTheSameTreeTwice(string id)
    {
        var scene = Assert.Single(SceneCatalog.All, entry => entry.Id == id);
        var firstRoot = scene.Build().Root;
        var secondRoot = scene.Build().Root;

        var first = Describe(firstRoot);
        Assert.Equal(SceneTree.Count(firstRoot), SceneTree.Count(secondRoot));
        Assert.Equal(SceneTree.Count(firstRoot), first.Count);
        Assert.Equal(first, Describe(secondRoot));
    }

    private static List<(string Type, string Text)> Describe(Control root) =>
        [
            .. Walk(root)
                .Select(control =>
                    (
                        control.GetType().Name,
                        control switch
                        {
                            Label label => label.Text,
                            Card card => card.Header,
                            _ => "",
                        }
                    )
                ),
        ];

    private static IEnumerable<Control> Walk(Control root)
    {
        yield return root;
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            foreach (var descendant in Walk(child))
                yield return descendant;
        }
    }
}
