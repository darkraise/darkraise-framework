using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Pins the demo token gallery (samples/.../TokenGalleryDemos.cs) to the colour tokens declared in
/// ThemeTokens.cs: every public colour-typed member must have a live specimen on the gallery page,
/// which claims to show "every design-system.md §3 colour token". Darkraise.Tests references only
/// src/, so this is a FILE-CONTENT scan (the retired LiteralBaselineTests idiom) — the token list is
/// parsed from ThemeTokens.cs source, no reflection, and each name is asserted present in the
/// gallery source. Adding a colour token without a gallery specimen fails here.
/// </summary>
public class TokenGalleryCoverageTests
{
    private static readonly string RepoRoot = LocateRepoRoot();

    private static readonly string ThemeTokensPath = Path.Combine(
        RepoRoot,
        "src",
        "Darkraise.Win32UI",
        "Theming",
        "ThemeTokens.cs"
    );

    private static readonly string GalleryPath = Path.Combine(
        RepoRoot,
        "samples",
        "Darkraise.Win32UIDemo",
        "Demos",
        "TokenGalleryDemos.cs"
    );

    // Colour-typed members that deliberately have no gallery row. Every entry needs a reason —
    // an unexplained exclusion is how coverage rots.
    private static readonly Dictionary<string, string> Exclusions = new()
    {
        // Window-chrome axis token (window-shell.md): applied by DWM to the window edge, not a
        // §3 colour token — it has no in-page specimen the gallery could paint.
        ["WindowBorderColor"] = "window-chrome axis token, rendered by DWM on the window edge",
        // Legacy numeric-scale member absent from design-system.md §3.1's token table; SurfaceBase
        // is the canon page-background token the gallery shows.
        ["Background"] = "legacy alias outside the §3.1 canon (SurfaceBase is the documented token)",
    };

    private static string LocateRepoRoot([CallerFilePath] string testFilePath = "")
    {
        // Tests execute from bin/<config>/<tfm>, so anchoring on CWD is fragile; walk up from
        // this file's own compile-time path instead, which survives any output layout.
        var dir = new DirectoryInfo(Path.GetDirectoryName(testFilePath)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;

        return dir?.FullName
            ?? throw new InvalidOperationException($"Could not locate repo root by walking up from '{testFilePath}'.");
    }

    private static List<string> ParseColourTokenNames(string themeTokensSource)
    {
        // Matches properties, expression-bodied members, and methods returning a colour type:
        //   public Color SurfaceBase { get; init; }
        //   public Color ScrimOwnerDim => new(0, 0, 0, 100);
        //   public ColorSet Primary { get; init; }
        //   public Color[] ChartColors { get; init; }
        //   public Color AccentBorderFor(ColorSet variant) => ...
        var member = new Regex(@"^\s*public\s+(?:Color(?:Set)?(?:\[\])?)\s+(\w+)", RegexOptions.Multiline);
        return member.Matches(themeTokensSource).Select(m => m.Groups[1].Value).Distinct().ToList();
    }

    [Fact]
    public void EveryColourToken_HasAGallerySpecimen()
    {
        var tokenNames = ParseColourTokenNames(File.ReadAllText(ThemeTokensPath));

        // Parse-shape guard: ThemeTokens currently declares 30+ colour-typed members; a near-empty
        // parse means the regex silently stopped matching, not that coverage is complete.
        Assert.True(
            tokenNames.Count >= 25,
            $"Parsed only {tokenNames.Count} colour-typed members from ThemeTokens.cs — the source-scan regex "
                + "no longer matches the member declaration shape and must be updated."
        );

        var gallerySource = File.ReadAllText(GalleryPath);
        var missing = tokenNames
            .Where(name => !Exclusions.ContainsKey(name))
            .Where(name => !Regex.IsMatch(gallerySource, $@"\b{Regex.Escape(name)}\b"))
            .ToList();

        Assert.True(
            missing.Count == 0,
            "The token gallery page claims to show every design-system.md §3 colour token, but these "
                + $"ThemeTokens members have no specimen in TokenGalleryDemos.cs: {string.Join(", ", missing)}. "
                + "Add a gallery row for each (or, only for a member that genuinely cannot be painted in-page, "
                + "add a reasoned entry to this test's exclusion list)."
        );
    }

    [Fact]
    public void ExclusionList_ContainsOnlyLiveTokenNames()
    {
        var tokenNames = ParseColourTokenNames(File.ReadAllText(ThemeTokensPath));
        var stale = Exclusions.Keys.Where(name => !tokenNames.Contains(name)).ToList();

        Assert.True(
            stale.Count == 0,
            $"Exclusion entries no longer match any ThemeTokens colour member (renamed or deleted): "
                + $"{string.Join(", ", stale)} — remove or update them."
        );
    }
}
