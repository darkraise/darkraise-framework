namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// The size-change cases live in many-cards-render-cost.acceptance.cs (A6/A7); these are the ones it lacks.
[Collection("ThemeManager")]
public class LabelRelayoutTests
{
    public LabelRelayoutTests() => ThemeManager.Initialize();

    [Fact]
    public void UnwrappedMetricsFollowScaleAndReapplyBoxConstraints()
    {
        using var window = new Window();
        using var label = new Label
        {
            OwnerWindow = window,
            Mono = true,
            Text = "00",
        };
        int hits = 0;
        try
        {
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f, 1f })
            {
                window.SetScalesForTest(scale, 1f);
                hits = 0;
                Label.NativeLayoutObserved = measured =>
                {
                    if (measured == label)
                        hits++;
                };
                var size = label.Measure(Offer);
                Assert.Equal(size, label.Measure(Offer));
                Assert.Equal(1, hits);
                Label.NativeLayoutObserved = null;
                label.Text = label.Text == "00" ? "11" : "00";
                Assert.Equal(size, label.Measure(Offer));
                label.Padding = new Padding(7, 3);
                foreach (string text in new[] { label.Text, "", "padded text" })
                {
                    label.Text = text;
                    var actual = label.Measure(Offer);
                    using var fresh = new Label
                    {
                        OwnerWindow = window,
                        Text = text,
                        Mono = true,
                        Padding = label.Padding,
                    };
                    Assert.Equal(fresh.Measure(Offer), actual);
                }
                label.Padding = Padding.Zero;
                label.Text = "00";
                label.Measure(Offer);
            }
        }
        finally
        {
            Label.NativeLayoutObserved = null;
        }
        label.Width = 77;
        label.Text = "a very long pinned label";
        using var pinned = new Label
        {
            OwnerWindow = window,
            Mono = true,
            Width = 77,
            Text = label.Text,
        };
        Assert.Equal(pinned.Measure(Offer), label.Measure(Offer));
    }

    [Fact]
    public void WidthAndMetricsMoveTheNextSibling()
    {
        using var left = new Label { Text = "i" };
        using var right = new Label { Text = "end" };
        var stack = new StackLayout(Orientation.Horizontal, 4);
        var bounds = new Rectangle(0, 0, 600, 60);
        stack.Arrange([left, right], bounds, default);
        int original = right.X;
        left.Text = "Wider WWWWWW";
        stack.Arrange([left, right], bounds, default);
        Assert.True(right.X > original);
        Assert.Equal(left.X + left.Width + 4, right.X);
        left.FontWeight = 700;
        left.Mono = true;
        stack.Arrange([left, right], bounds, default);
        var actual = (left.Bounds, right.Bounds);
        Label.BypassMeasureCache = true;
        try
        {
            using var a = new Label
            {
                Text = left.Text,
                Mono = true,
                FontWeight = 700,
            };
            using var b = new Label { Text = "end" };
            stack.Arrange([a, b], bounds, default);
            Assert.Equal((a.Bounds, b.Bounds), actual);
        }
        finally
        {
            Label.BypassMeasureCache = false;
        }
    }

    [Fact]
    public void WrappedResizeGainsAndLosesVerticalScroll()
    {
        using var viewer = new ScrollViewer
        {
            IsVisualNode = true,
            Width = 160,
            Height = 80,
        };
        var value = new Label { Text = "short", Wrap = true };
        viewer.Add(value);
        viewer.PerformLayout();
        Assert.Equal(0, viewer.MaxScrollY);
        value.Text = string.Concat(Enumerable.Repeat("long words ", 80));
        viewer.PerformLayout();
        Assert.True(viewer.MaxScrollY > 0);
        var actual = (viewer.MaxScrollY, value.Bounds);
        Label.BypassMeasureCache = true;
        try
        {
            using var reference = new ScrollViewer
            {
                IsVisualNode = true,
                Width = 160,
                Height = 80,
            };
            var copy = new Label { Text = value.Text, Wrap = true };
            reference.Add(copy);
            reference.PerformLayout();
            Assert.Equal((reference.MaxScrollY, copy.Bounds), actual);
        }
        finally
        {
            Label.BypassMeasureCache = false;
        }
        value.Text = "short";
        viewer.PerformLayout();
        Assert.Equal(0, viewer.MaxScrollY);
    }

    // The host stays a non-visual node with no handle: RequestHostLayout stops at the nearest such
    // host, but that host's own PerformLayout cannot arrange (and so measure) its children headlessly.
    private static readonly Size Offer = new(400, 100);

    public static TheoryData<string, Func<Label>, Action<Label>, bool, int> KeptRequests() =>
        new()
        {
            {
                "mono toggle",
                () =>
                    new Label { Text = "00" },
                l => l.Mono = true,
                true,
                1
            },
            {
                "never measured",
                () =>
                    new Label { Text = "00", Mono = true },
                l => l.Text = "11",
                false,
                1
            },
        };

    [Theory]
    [MemberData(nameof(KeptRequests))]
    public void ChangesThatKeepTodaysLayoutRequest(
        string name,
        Func<Label> create,
        Action<Label> change,
        bool measureFirst,
        int expectedLayouts
    )
    {
        _ = name;
        var label = create();
        var host = new CountingLayoutHost();
        host.Add(label);
        if (measureFirst)
            label.Measure(Offer);

        int before = host.Layouts;
        change(label);

        Assert.Equal(before + expectedLayouts, host.Layouts);
    }

    private sealed class CountingLayoutHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }
}
