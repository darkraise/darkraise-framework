namespace Darkraise.Tests.Win32UI;

using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DatePickerTests
{
    public DatePickerTests() => ThemeManager.Initialize();

    private const int W = 200;
    private const int H = 32;

    private static DatePicker Arrange(Action<DatePicker>? configure = null)
    {
        var picker = new DatePicker();
        configure?.Invoke(picker);
        picker.IsVisualNode = true;
        picker.ArrangeOverride(new Rectangle(0, 0, W, H));
        return picker;
    }

    private static RecordingDrawingContext Render(DatePicker picker)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(picker, ctx, W, H);
        return ctx;
    }

    [Fact]
    public void SelectedDate_RendersWithDefaultFormat()
    {
        var picker = Arrange(p => p.SelectedDate = new DateTime(2026, 6, 15));
        var ctx = Render(picker);
        Assert.Contains(ctx.Texts, t => t.Text == "2026-06-15");
    }

    [Fact]
    public void NoSelection_RendersPlaceholder()
    {
        var picker = Arrange();
        var ctx = Render(picker);
        Assert.Contains(ctx.Texts, t => t.Text == "Select date");
    }

    [Fact]
    public void Culture_FormatsDisplayedDate()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        var picker = Arrange(p =>
        {
            p.Format = "dd MMMM yyyy";
            p.Culture = de;
            p.SelectedDate = new DateTime(2026, 6, 15);
        });
        var ctx = Render(picker);
        Assert.Contains(ctx.Texts, t => t.Text == new DateTime(2026, 6, 15).ToString("dd MMMM yyyy", de));
    }

    [Fact]
    public void DateChanged_EventRaised()
    {
        var picker = Arrange();
        DateTime? received = null;
        picker.DateChanged += d => received = d;
        picker.SelectedDate = new DateTime(2026, 1, 2);
        Assert.Equal(new DateTime(2026, 1, 2), received);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_NotSurface1()
    {
        var picker = new DatePicker();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, picker.CurrentBoxStyle.Background);
    }
}
