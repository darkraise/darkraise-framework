namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class LabelMonoTests
{
    public LabelMonoTests() => ThemeManager.Initialize();

    [Fact]
    public void Mono_PaintsWithMonoFontFamily()
    {
        var label = new Label { Text = "Ln 46, Col 30", Mono = true };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 200, 20));

        var recorded = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontFamilyMono, recorded.FontFamily);
    }

    [Fact]
    public void Default_PaintsWithUiFontFamily()
    {
        var label = new Label { Text = "Ready" };
        var ctx = new RecordingDrawingContext();

        label.OnPaintContent(ctx, new Rectangle(0, 0, 200, 20));

        var recorded = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontFamily, recorded.FontFamily);
    }

    [Fact]
    public void Mono_MeasuresWithMonoFamily()
    {
        // Narrow proportional glyphs are wider in a monospace face; if measurement
        // kept the UI family, the mono draw would clip on the trailing edge.
        var mono = new Label { Text = "iiiiiiiiiiii", Mono = true };
        var regular = new Label { Text = "iiiiiiiiiiii" };
        var available = new Size(10000, 100);

        Assert.True(mono.MeasureOverride(available).Width > regular.MeasureOverride(available).Width);
    }

    [Fact]
    public void Mono_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var host = new CountingLayoutHost();
        var label = new Label { Text = "12:34:56" };
        host.Add(label);

        int baseline = host.Layouts;
        label.Mono = false; // same value: guarded setter must not relayout
        Assert.Equal(baseline, host.Layouts);
        label.Mono = true; // glyph widths change, so the measured size does too
        Assert.Equal(baseline + 1, host.Layouts);
    }

    [Fact]
    public void Builder_Mono_SetsMono()
    {
        var label = View.Label("125%").Mono().Build();
        Assert.True(label.Mono);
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
