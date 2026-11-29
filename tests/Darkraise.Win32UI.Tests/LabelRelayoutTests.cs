namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// The size-change cases live in many-cards-render-cost.acceptance.cs (A6/A7); these are the ones it lacks.
[Collection("ThemeManager")]
public class LabelRelayoutTests
{
    public LabelRelayoutTests() => ThemeManager.Initialize();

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
