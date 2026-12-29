namespace Darkraise.Win32UI.Tests.Scenes;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CardsSceneTests
{
    public CardsSceneTests() => ThemeManager.Initialize();

    [Fact]
    public void FailedMetricsDoNotReportASuccessfulLayout()
    {
        int observed = 0;
        var previous = DWriteTextMeasurer.LayoutCreatedForTest;
        try
        {
            DWriteTextMeasurer.LayoutCreatedForTest = () => observed++;
            var metrics = new DWRITE_TEXT_METRICS { WidthIncludingTrailingWhitespace = 48, Height = 20 };
            const int InvalidArgument = unchecked((int)0x80070057);
            Assert.Throws<ArgumentException>(() => DWriteTextMeasurer.MeasuredSize(InvalidArgument, metrics));
            Assert.Equal(0, observed);
            Assert.Equal((48f, 20f), DWriteTextMeasurer.MeasuredSize(0, metrics));
            Assert.Equal(1, observed);
        }
        finally
        {
            DWriteTextMeasurer.LayoutCreatedForTest = previous;
        }
    }

    [Fact]
    public void FailedMetricsReportTheirOwnErrorNotAnOlderOneOfTheThread()
    {
        const int ElementNotAvailable = unchecked((int)0x80040201);
        const int InvalidArgument = unchecked((int)0x80070057);
        // Leaves its error object on the thread, as a UI Automation provider that refuses a call does.
        _ = Marshal.GetHRForException(Marshal.GetExceptionForHR(ElementNotAvailable));

        Assert.Throws<ArgumentException>(() => DWriteTextMeasurer.MeasuredSize(InvalidArgument, default));
    }

    [Fact]
    public void EditedCardReusesOtherLabelLayouts()
    {
        var offer = new Size(960, int.MaxValue);
        var hits = new Dictionary<Label, int>();
        Label.NativeLayoutObserved = l => hits[l] = hits.GetValueOrDefault(l) + 1;
        try
        {
            var scene = CardsScene.Build();
            using var root = (ScrollViewer)scene.Root;
            var panel = Assert.IsType<WrapPanel>(Assert.Single(root.Children));
            var labels = Walk(panel).OfType<Label>().ToArray();
            Assert.Equal(900, labels.Length);
            var target = Assert.Single(labels, l => l.Text == "Value 25.1");
            var size = panel.Measure(offer);
            Console.WriteLine($"cold identities={hits.Count} layouts={hits.Values.Sum()}");
            Assert.All(labels, label => Assert.True(hits.GetValueOrDefault(label) > 0));
            hits.Clear();
            Assert.Equal(size, panel.Measure(offer));
            Console.WriteLine($"warm identities={hits.Count} layouts={hits.Values.Sum()}");
            Assert.Empty(hits);
            scene.Step(0);
            var edited = panel.Measure(offer);
            Console.WriteLine(
                $"edit target={hits.GetValueOrDefault(target)} unrelated={hits.Where(pair => pair.Key != target).Sum(pair => pair.Value)}"
            );
            Assert.True(hits.GetValueOrDefault(target) > 0);
            Assert.All(labels.Where(l => l != target), l => Assert.False(hits.ContainsKey(l)));
            Label.NativeLayoutObserved = null;
            var bounds = new Rectangle(0, 0, edited.Width, edited.Height);
            panel.ArrangeOverride(bounds);
            var candidateBounds = Walk(panel).Select(c => c.Bounds).ToArray();
            Label.BypassMeasureCache = true;
            var reference = CardsScene.Build();
            using var other = (ScrollViewer)reference.Root;
            reference.Step(0);
            var fresh = Assert.IsType<WrapPanel>(Assert.Single(other.Children));
            Assert.Equal(fresh.Measure(offer), edited);
            fresh.ArrangeOverride(bounds);
            Assert.Equal(Walk(fresh).Select(c => c.Bounds).ToArray(), candidateBounds);
        }
        finally
        {
            Label.NativeLayoutObserved = null;
            Label.BypassMeasureCache = false;
        }
    }

    [Fact]
    public void CachedMetricsTrackActualInputs()
    {
        using var label = new Label { Text = "iiii WWWW", MaxWidth = 180 };
        foreach (var wrap in new[] { false, true, false })
        foreach (var mono in new[] { false, true })
        foreach (int weight in new[] { 400, 700 })
        foreach (int width in new[] { 50, 300 })
        {
            label.Wrap = wrap;
            label.Mono = mono;
            label.FontWeight = weight;
            using var fresh = new Label
            {
                Text = label.Text,
                Wrap = wrap,
                Mono = mono,
                FontWeight = weight,
                MaxWidth = 180,
            };
            var offer = new Size(width, 400);
            var actual = label.Measure(offer);
            Label.BypassMeasureCache = true;
            try
            {
                Assert.Equal(fresh.Measure(offer), actual);
            }
            finally
            {
                Label.BypassMeasureCache = false;
            }
        }
    }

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
