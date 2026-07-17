namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Launcher;

/// <summary>
/// The launcher's app roster. The photo editor left the track in Stage 2 (deferred to the
/// darkfoto repository, commit 9e74754), so the launcher ships exactly four cards.
/// </summary>
[Collection("ThemeManager")]
public class ShowcaseAppsTests
{
    public ShowcaseAppsTests() => ThemeManager.Initialize();

    [Fact]
    public void Launcher_ShipsExactlyFourApps()
    {
        Assert.Equal(4, ShowcaseApps.All.Count);
    }

    [Fact]
    public void Launcher_HasNoPhotoApp()
    {
        Assert.DoesNotContain(ShowcaseApps.All, a => a.Key == "photo");
    }

    [Fact]
    public void Launcher_AppsAreTheFourTrackStagesInOrder()
    {
        Assert.Equal(["settings", "dashboard", "code-editor", "datamanager"], ShowcaseApps.All.Select(a => a.Key));
        Assert.Equal([1, 2, 3, 4], ShowcaseApps.All.Select(a => a.Stage));
    }

    [Fact]
    public void DashboardCard_UsesTheStockZapIcon_NotALetterMark()
    {
        var dashboard = Assert.Single(ShowcaseApps.All, a => a.Key == "dashboard");
        Assert.Equal("", dashboard.Mark);
        Assert.Equal(Darkraise.Win32UI.Controls.IconKind.Zap, dashboard.Icon);
    }

    [Fact]
    public void CodeEditorCard_WaitsOutItsAnalysisSpinnerInCaptures()
    {
        var card = Assert.Single(ShowcaseApps.All, a => a.Key == "code-editor");
        Assert.Equal("D", card.Mark);
        Assert.True(card.CaptureSettleMs > 4000, "captures must outlast the ~4s analysis spinner");
    }

    [Fact]
    public void OtherCards_KeepTheDefaultCaptureSettle()
    {
        Assert.All(ShowcaseApps.All.Where(a => a.Key != "code-editor"), a => Assert.Equal(400, a.CaptureSettleMs));
    }
}
