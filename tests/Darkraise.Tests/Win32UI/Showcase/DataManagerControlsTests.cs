namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager;
using Darkraise.Win32UIShowcase.DataManager.Controls;

/// <summary>
/// The two app-local composites (spec §8): the date-range trigger and the bulk-action selection
/// bar. Constructed HWND-free (the popover/menu paths need a live window and are runtime-verified).
/// </summary>
[Collection("ThemeManager")]
public class DataManagerControlsTests
{
    public DataManagerControlsTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    [Fact]
    public void DateRangeField_BootLabelIsTheDefaultWindow()
    {
        using var field = new DateRangeField();
        Assert.Equal("Apr 6 – Jul 6, 2026", field.Text);
    }

    [Fact]
    public void DateRangeField_TextRoundTrips()
    {
        using var field = new DateRangeField();
        field.Text = "May 1 – Jun 30, 2026";
        Assert.Equal("May 1 – Jun 30, 2026", field.Text);
    }

    [Fact]
    public void DateRangeField_SetSelectedRange_DoesNotThrow_WithoutAWindow()
    {
        using var field = new DateRangeField();
        field.SetSelectedRange(DataManagerSeed.RangeDefaultStart, DataManagerSeed.RangeDefaultEnd);
    }

    [Fact]
    public void SelectionBar_CountTextRoundTrips()
    {
        using var bar = new SelectionBar();
        bar.CountText = "3 users selected";
        Assert.Equal("3 users selected", bar.CountText);
    }
}
