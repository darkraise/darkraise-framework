namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-3.11: the theme's <see cref="Radius"/> axis has four values but
/// <c>DWMWA_WINDOW_CORNER_PREFERENCE</c> only offers four coarse corner shapes of its own
/// (<c>NativeConstants.cs</c>: <c>DWMWCP_DEFAULT</c>=0, <c>DWMWCP_DONOTROUND</c>=1,
/// <c>DWMWCP_ROUND</c>=2, <c>DWMWCP_ROUNDSMALL</c>=3), so <see cref="PopupChrome.CornerPreferenceFor"/>
/// maps one onto the other losslessly except that <see cref="Radius.Rounded"/> and
/// <see cref="Radius.Pill"/> both have to collapse onto <c>DWMWCP_ROUND</c> — DWM has no larger corner
/// to give Pill. This pins only that pure table. The actual DWM call
/// (<see cref="PopupChrome.RoundCorners"/>), applying it when a popup opens, and re-applying it on a
/// live Radius change all need a real popup HWND and are MANUAL-VERIFY — see
/// <c>PopoverCornerPreferenceTests</c>/<c>MenuPopupThemeTests</c> for what those seams DO let us pin (the resolved
/// value, not the on-screen frame).
/// </summary>
public class PopupChromeTests
{
    [Theory]
    [InlineData(Radius.Sharp, 1)] // DWMWCP_DONOTROUND
    [InlineData(Radius.Subtle, 3)] // DWMWCP_ROUNDSMALL
    [InlineData(Radius.Rounded, 2)] // DWMWCP_ROUND
    [InlineData(Radius.Pill, 2)] // DWMWCP_ROUND — no 5th DWM value, so Pill shares Rounded's
    public void CornerPreferenceFor_MapsTheRadiusAxis(Radius radius, int expectedCornerPreference) =>
        Assert.Equal(expectedCornerPreference, PopupChrome.CornerPreferenceFor(radius));

    /// <summary>
    /// Pinned separately from the table above so a reader sees this collapse is INTENDED — DWM's
    /// four values cannot distinguish Rounded from Pill — rather than mistaking it for a copy-paste
    /// slip in the switch.
    /// </summary>
    [Fact]
    public void CornerPreferenceFor_RoundedAndPillDeliberatelyCollapseToTheSameValue() =>
        Assert.Equal(PopupChrome.CornerPreferenceFor(Radius.Rounded), PopupChrome.CornerPreferenceFor(Radius.Pill));
}
