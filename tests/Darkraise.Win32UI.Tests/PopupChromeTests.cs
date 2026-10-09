namespace Darkraise.Win32UI.Tests;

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

    /// <summary>
    /// <see cref="PopupChrome.CornerPreferenceFor"/>'s default arm falls back to <c>DWMWCP_ROUND</c> rather
    /// than throwing (an unmapped value reaching it at runtime — via a persisted, unvalidated
    /// <c>ThemeState</c> — must stay cosmetic, not terminate the app), so a future fifth <see cref="Radius"/>
    /// member would silently resolve there too and no runtime signal would ever catch it. This closes that
    /// gap at TEST time instead: it reflects over every member the CLR actually reports for
    /// <see cref="Radius"/> and requires each one to appear in <see cref="RadiusMembersThisSuiteCovers"/>,
    /// so declaring a new member without adding it here fails this test immediately, rather than only
    /// affecting the one user who ever selects it. Only that LISTING is enforced — giving the member a
    /// deliberate mapping arm in the switch above remains a convention the failure message prompts for,
    /// not something this test itself verifies.
    /// </summary>
    private static readonly HashSet<Radius> RadiusMembersThisSuiteCovers =
    [
        Radius.Sharp,
        Radius.Subtle,
        Radius.Rounded,
        Radius.Pill,
    ];

    [Fact]
    public void CornerPreferenceFor_CoversEveryDeclaredRadiusMember()
    {
        var declared = Enum.GetValues<Radius>();

        foreach (var radius in declared)
            Assert.True(
                RadiusMembersThisSuiteCovers.Contains(radius),
                $"Radius.{radius} is declared but has no expected mapping here — add one (and a deliberate "
                    + $"arm in PopupChrome.CornerPreferenceFor's switch) rather than letting it fall through "
                    + $"to the DWMWCP_ROUND default unnoticed."
            );

        // The reverse direction: a stale entry left in RadiusMembersThisSuiteCovers after a member is
        // removed would otherwise go unnoticed by the loop above.
        Assert.Equal(declared.Length, RadiusMembersThisSuiteCovers.Count);
    }
}
