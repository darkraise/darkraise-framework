namespace Darkraise.Tests.Win32UI.Draml;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDramlShowcase;
using Darkraise.Win32UIShowcase.Dashboard.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.Settings.ViewModels;
using Xunit;

/// <summary>
/// Correctness gate for the Win32UIDramlShowcase screen bodies: each screen's <c>.draml</c> file must
/// load against the SAME shared ViewModel its shim hosts it with, so every <c>{Bind ...}</c> and
/// <c>Command="..."</c> resolves against a real member (the loader reflects these at parse time and
/// throws a positioned <see cref="DramlParseException"/> otherwise). The app-local custom elements
/// (AccentSwatchRow/SelectionBar/AppMark) are registered first, exactly as the app does at startup;
/// SettingRow and CardHead are library elements.
/// The files are read from the source tree, so no ProjectReference to the sample app's output is needed.
/// </summary>
[Collection("ThemeManager")]
public class DramlShowcaseParseTests
{
    public DramlShowcaseParseTests()
    {
        ThemeManager.Initialize();
        CustomElements.Register();
    }

    [Fact]
    public void Settings_screen_parses_against_its_view_model() => AssertParses("Settings/SettingsView", new SettingsViewModel());

    // The Dashboard shim hosts the body with an OverviewViewModel (the shell VM is an AppShellViewModel;
    // the markup binds the overview's stats/chart-range/runs), so that is the correctness DataContext.
    [Fact]
    public void Dashboard_screen_parses_against_its_view_model() =>
        AssertParses("Dashboard/DashboardShellView", new OverviewViewModel());

    [Fact]
    public void DataManager_screen_parses_against_its_view_model() =>
        AssertParses("DataManager/DataManagerView", new DataManagerViewModel());

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Headless correctness test; the sample app roots its own assembly (TrimmerRootAssembly) for the real runs."
    )]
    private static void AssertParses(string relativePath, object dataContext)
    {
        var path = Path.Combine(ScreensDirectory, relativePath + ".draml");
        var view = DramlView.LoadFile(path, dataContext);
        Assert.NotNull(view.Root);
    }

    private static string ScreensDirectory
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                dir = dir.Parent;
            if (dir is null)
                throw new DirectoryNotFoundException("Could not locate the repository root from the test assembly location.");
            return Path.Combine(dir.FullName, "samples", "Darkraise.Win32UIDramlShowcase");
        }
    }
}
