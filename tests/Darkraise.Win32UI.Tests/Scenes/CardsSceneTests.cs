namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CardsSceneTests
{
    public CardsSceneTests() => ThemeManager.Initialize();

    [Fact]
    public void Holds50Cards_AndAtLeast1400Controls()
    {
        var built = CardsScene.Build();

        var viewer = Assert.IsType<ScrollViewer>(built.Root);
        var panel = Assert.IsType<WrapPanel>(Assert.Single(viewer.Children));
        Assert.Equal(50, panel.Children.Count);
        Assert.All(panel.Children, child => Assert.IsType<Card>(child));
        Assert.Equal(1852, SceneTree.Count(built.Root));

        var entry = Assert.Single(SceneCatalog.All, scene => scene.Id == "cards-50");
        Assert.Equal(200, entry.Frames);
        Assert.Contains("cards-50", SceneCatalog.Ids);
    }

    [Fact]
    public void BuildsTheSameTreeTwice()
    {
        var first = Describe(CardsScene.Build().Root);
        var second = Describe(CardsScene.Build().Root);

        Assert.Equal(1852, first.Count);
        Assert.Contains(("Card", "Card 50"), first);
        Assert.Contains(("Label", "Value 50.9"), first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Step_AlternatesOneLabelOfCard25()
    {
        var built = CardsScene.Build();
        var panel = Assert.IsType<WrapPanel>(Assert.Single(((ScrollViewer)built.Root).Children));
        var labels = Walk(built.Root).OfType<Label>().ToList();
        var original = labels.ConvertAll(label => label.Text);

        built.Step(0);

        var changed = labels.Where((label, index) => label.Text != original[index]).ToList();
        var only = Assert.Single(changed);
        Assert.Contains(only, Walk(panel.Children[24]));
        Assert.True(only.Text.Length > 40, $"the step's text has {only.Text.Length} characters");

        built.Step(1);

        Assert.Equal(original, labels.ConvertAll(label => label.Text));
    }

    internal static List<(string Type, string Text)> Describe(Control root) =>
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

    internal static IEnumerable<Control> Walk(Control root)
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
