namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class LabelRelayoutTests
{
    public LabelRelayoutTests() => ThemeManager.Initialize();

    // The host stays a non-visual node with no handle: RequestHostLayout stops at the nearest such
    // host, but that host's own PerformLayout cannot arrange (and so measure) its children headlessly.
    private static readonly Size Offer = new(400, 100);

    [Fact]
    public void ASameSizeTextChangeRequestsNoHostLayout()
    {
        var (host, label) = MeasuredInHost(new Label { Text = "00", Mono = true });

        int before = host.Layouts;
        label.Text = "11";
        Assert.Equal(before, host.Layouts);

        label.Text = "000";
        Assert.Equal(before + 1, host.Layouts);
    }

    public static TheoryData<string, Func<Label>, Action<Label>, bool, int> KeptRequests() =>
        new()
        {
            {
                "wrapping",
                () =>
                    new Label
                    {
                        Text = "aa",
                        Wrap = true,
                        Width = 200,
                    },
                l => l.Text = "bb",
                true,
                1
            },
            {
                "empty to text",
                () =>
                    new Label { Text = "" },
                l => l.Text = "x",
                true,
                1
            },
            {
                "text to empty",
                () =>
                    new Label { Text = "x" },
                l => l.Text = "",
                true,
                1
            },
            {
                "font size",
                () =>
                    new Label { Text = "Size", FontSizeKind = FontSize.Md },
                l => l.FontSizeKind = FontSize.Lg,
                true,
                1
            },
            {
                "font weight",
                () =>
                    new Label { Text = "Weight" },
                l => l.FontWeight = 700,
                true,
                1
            },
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
            {
                "pinned width",
                () =>
                    new Label { Text = "00", Width = 120 },
                l => l.Text = "000",
                true,
                0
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

    private static (CountingLayoutHost Host, Label Label) MeasuredInHost(Label label)
    {
        var host = new CountingLayoutHost();
        host.Add(label);
        label.Measure(Offer);
        return (host, label);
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
