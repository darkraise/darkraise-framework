using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Task 8.1 (T-9 stopgap): freezes the count of known hardcoded-literal patterns that
/// survived the Phase 1-2 token sweep over Controls/** and Builder/**. Each pinned count is a
/// ceiling, not a target — nonzero pins are expected and correct, and this test must NOT be
/// used to "fix" any matched site. It exists only to stop the count from silently growing
/// again while Task 8.2's DRUI020 analyzer is built; once that analyzer lands, this file is
/// retired.
///
/// Ratchet direction is enforced both ways: <c>actual &gt; pinned</c> fails as a regression,
/// and <c>actual &lt; pinned</c> also fails (with a distinct message) so a genuine cleanup
/// doesn't silently loosen the ratchet — the pin must be lowered in the same change.
/// </summary>
public class LiteralBaselineTests
{
    private static readonly string RepoRoot = LocateRepoRoot();

    private static readonly string[] ScopeDirectories =
    [
        Path.Combine(RepoRoot, "src", "Darkraise.Win32UI", "Controls"),
        Path.Combine(RepoRoot, "src", "Darkraise.Win32UI", "Builder"),
    ];

    // Cached once: every [Fact] below re-scans the same immutable file set, and re-reading
    // ~335 source files five times over would defeat the "<1s, no process spawning" budget.
    private static readonly IReadOnlyList<(string RelativePath, string[] Lines)> ScopeFiles = LoadScopeFiles();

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

    private static IReadOnlyList<(string RelativePath, string[] Lines)> LoadScopeFiles() =>
        ScopeDirectories
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Select(f => (RelativePath: Path.GetRelativePath(RepoRoot, f), Lines: File.ReadAllLines(f)))
            .ToList();

    private static List<(string RelativePath, int LineNumber, string Text)> FindMatches(Regex pattern)
    {
        var matches = new List<(string, int, string)>();
        foreach (var (relativePath, lines) in ScopeFiles)
        {
            for (var i = 0; i < lines.Length; i++)
            {
                if (pattern.IsMatch(lines[i]))
                    matches.Add((relativePath, i + 1, lines[i].Trim()));
            }
        }
        return matches;
    }

    private static void AssertRatchet(string patternName, Regex pattern, int pinnedCount)
    {
        var matches = FindMatches(pattern);
        var actual = matches.Count;

        if (actual > pinnedCount)
        {
            var offenders = string.Join(Environment.NewLine, matches.Select(m => $"  {m.RelativePath}:{m.LineNumber}: {m.Text}"));
            Assert.Fail(
                $"Literal ratchet violated for '{patternName}': found {actual} matches, pinned baseline is {pinnedCount}. "
                    + "New hardcoded literals of this shape must resolve from a theme token or a documented §3.6 named "
                    + $"rule (see design-system.md §12) rather than being added inline. Offending sites:{Environment.NewLine}{offenders}"
            );
        }

        if (actual < pinnedCount)
        {
            Assert.Fail(
                $"Literal ratchet for '{patternName}' improved: found {actual} matches, pinned baseline is {pinnedCount}. "
                    + $"Lower the pinned count for this pattern in {nameof(LiteralBaselineTests)} to {actual} so the ratchet "
                    + "stays honest — do not leave slack between the measured count and the pin."
            );
        }
    }

    // ── Pattern 1: inline colors ────────────────────────────────────────────
    // `new Color(` whose first argument starts with a digit — i.e. a literal channel value
    // such as `new Color(255, 255, 255)`. Deliberately excludes forwarding calls like
    // `new Color(fg.R, fg.G, fg.B)`, which are not hardcoded literals.
    private static readonly Regex InlineColorPattern = new(@"new Color\(\s*\d", RegexOptions.Compiled);

    [Fact]
    public void InlineColors_MatchPinnedBaseline() => AssertRatchet("inline colors: new Color(<digit>…)", InlineColorPattern, 20);

    // ── Pattern 2: hardcoded font-family strings ────────────────────────────
    // Any string literal opening with a known family name. Phases 1-2 already routed every
    // font family in Controls/Builder through Tokens.FontFamily / Tokens.FontFamilyMono, so
    // the current baseline is legitimately zero — the definitions in Theming/ThemeTokens.cs
    // are out of scope for this ratchet (they ARE the token, not a bypass of it).
    private static readonly Regex FontFamilyPattern = new(@"""(Consolas|Segoe|Cascadia|Arial|Calibri)", RegexOptions.Compiled);

    [Fact]
    public void FontFamilyStrings_MatchPinnedBaseline() => AssertRatchet("font-family strings", FontFamilyPattern, 0);

    // ── Pattern 3: duration ints ─────────────────────────────────────────────
    // `TimeSpan.FromMilliseconds(` fed a numeric literal, e.g. animation/transition durations
    // defined inline instead of via a shared duration token.
    private static readonly Regex DurationPattern = new(@"TimeSpan\.FromMilliseconds\(\s*\d", RegexOptions.Compiled);

    [Fact]
    public void DurationInts_MatchPinnedBaseline() =>
        AssertRatchet("duration ints: TimeSpan.FromMilliseconds(<digit>…)", DurationPattern, 12);

    // ── Pattern 4: weight ints ───────────────────────────────────────────────
    // A numeric literal fed directly to a `fontWeight:` argument or `FontWeight =` assignment,
    // instead of a Tokens.FontWeight* named constant.
    private static readonly Regex WeightPattern = new(@"fontWeight:\s*\d|FontWeight\s*=\s*\d", RegexOptions.Compiled);

    [Fact]
    public void WeightInts_MatchPinnedBaseline() =>
        AssertRatchet("weight ints: fontWeight:/FontWeight= <digit>", WeightPattern, 1);

    // ── Pattern 5: 10f-class font sizes ──────────────────────────────────────
    // Two narrow shapes: a switch-expression arm resolving to the literal `10f` (the
    // Badge/Avatar/HoverCard dot-size and slide-distance survivors), and a numeric literal fed
    // to a `fontSize:` argument. This intentionally does NOT catch every hardcoded float in
    // Controls/Builder — sibling switch arms like `8f`/`12f` and unrelated geometry/premultiply
    // floats (padding, radii, opacity ramps, blur radii, etc.) are out of scope; a regex that
    // flagged every bare float would explode with noise unrelated to font sizing.
    private static readonly Regex FontSizePattern = new(@"=>\s*10f|fontSize:\s*\d", RegexOptions.Compiled);

    [Fact]
    public void FontSizeLiterals_MatchPinnedBaseline() => AssertRatchet("10f-class font sizes", FontSizePattern, 3);
}
