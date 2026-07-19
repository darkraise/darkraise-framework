namespace Darkraise.Tests.Win32UI.Draml;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Smoke test guarding the Win32UIDramlDemo gallery against page rot: every shipped <c>.draml</c> page
/// must parse with a null DataContext (the gallery pages are authored with literal attributes only).
/// The files are read from the source tree so no ProjectReference to the sample app is required.
/// </summary>
[Collection("ThemeManager")]
public class DramlDemoPagesParseTests
{
    public DramlDemoPagesParseTests() => ThemeManager.Initialize();

    public static TheoryData<string> PageFiles
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var path in Directory.EnumerateFiles(PagesDirectory, "*.draml", SearchOption.AllDirectories))
                data.Add(path);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(PageFiles))]
    public void Page_parses_without_throwing(string path)
    {
        var markup = File.ReadAllText(path);
        var view = ParseMarkup(markup);
        Assert.NotNull(view.Root);
    }

    // DramlView.Parse is [RequiresUnreferencedCode]; the pages use only literal attributes (no {Bind}/
    // Command), so nothing is reflected over here and the suppression is safe for this headless test.
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026",
        Justification = "Gallery pages use literal attributes only; Parse reflects over nothing with a null DataContext."
    )]
    private static DramlView ParseMarkup(string markup) => DramlView.Parse(markup, null);

    private static string PagesDirectory
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                dir = dir.Parent;
            if (dir is null)
                throw new DirectoryNotFoundException("Could not locate the repository root from the test assembly location.");
            return Path.Combine(dir.FullName, "samples", "Darkraise.Win32UIDramlDemo", "Pages");
        }
    }
}
