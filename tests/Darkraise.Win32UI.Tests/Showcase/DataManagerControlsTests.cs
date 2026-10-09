namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager.Controls;

/// <summary>
/// The app-local bulk-action selection bar (spec §8), constructed HWND-free. The date-range trigger
/// is now the framework <c>DateRangePicker</c> (see DateRangePickerTests), no longer an app composite.
/// </summary>
[Collection("ThemeManager")]
public class DataManagerControlsTests
{
    public DataManagerControlsTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    [Fact]
    public void SelectionBar_CountTextRoundTrips()
    {
        using var bar = new SelectionBar();
        bar.CountText = "3 users selected";
        Assert.Equal("3 users selected", bar.CountText);
    }
}
