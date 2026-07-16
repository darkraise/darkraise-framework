using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Ratchet stopgap: freezes the count of known hardcoded-literal patterns that survived the
/// token sweep over Controls/** and Builder/**. Each pinned count is a ceiling, not a target —
/// nonzero pins are expected and correct, and this test must NOT be used to "fix" any matched
/// site. It exists only to stop the count from silently growing again while the DRUI020
/// analyzer is built; once that analyzer lands, this file is retired.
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

    // Counts occurrences, not lines: a line carrying two violations (e.g. both branches of a
    // ternary calling `new Color(<digit>…)`) must count as two, or a second violation added to
    // an already-flagged line would slip past the ratchet unnoticed.
    private static List<(string RelativePath, int LineNumber, string Text)> FindMatches(Regex pattern)
    {
        var matches = new List<(string, int, string)>();
        foreach (var (relativePath, lines) in ScopeFiles)
        {
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match match in pattern.Matches(lines[i]))
                    matches.Add((relativePath, i + 1, $"{lines[i].Trim()}  [match: \"{match.Value}\"]"));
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
    public void InlineColors_MatchPinnedBaseline() =>
        // Task 8.2b wave 1 (rulings 3/4): the Carousel media-scrim pair and ModalDialog backdrop
        // resolve from the §3.6 per-role scrim constants, and the Carousel arrow glyph pair moved
        // to a [ThemeExempt] target-typed field — 5 fewer matches (17 -> 12).
        // Task 8.2b wave 2: Badge's accent on-color white resolves via the §3.4
        // ColorHelper.GetContrastForeground rule, Kbd's inset-shadow black went away with
        // the whole shadow (replaced by the spec'd BorderSubtle inside-bottom hairline), and
        // Drawer's eased backdrop composes from Tokens.ScrimModalBackdrop — 3 fewer
        // matches (12 -> 9).
        AssertRatchet("inline colors: new Color(<digit>…)", InlineColorPattern, 9);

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
        // Task 5.2a (M-29): ModalDialog.OpenDuration/CloseDuration and Drawer.OpenDuration/CloseDuration
        // dropped their TimeSpan.FromMilliseconds(<literal>) defaults in favour of a nullable-backed
        // property whose default reads the live §7 motion tokens — 4 fewer matches (12 -> 8).
        // Task 5.6 (M-30): Carousel.TransitionDuration adopts the same idiom (240ms §7 expressive
        // default, off the 350ms literal) — 1 fewer match (8 -> 7).
        // Task 8.2b wave 2: Sidebar.TransitionDuration, TabControl.ContentAnimationDuration,
        // Swap.Duration, and Transition.Duration all adopt the same idiom (their §7 tokens:
        // 240 expressive / 90 micro / 150 state / 180 open) — 4 fewer matches (7 -> 3). The
        // survivors are the exempt DockPane slide default and the Tooltip/HoverCard dwells.
        AssertRatchet("duration ints: TimeSpan.FromMilliseconds(<digit>…)", DurationPattern, 3);

    // ── Pattern 4: weight ints ───────────────────────────────────────────────
    // A numeric literal fed directly to a `fontWeight:` argument or `FontWeight =` assignment,
    // instead of a Tokens.FontWeight* named constant.
    private static readonly Regex WeightPattern = new(@"fontWeight:\s*\d|FontWeight\s*=\s*\d", RegexOptions.Compiled);

    [Fact]
    public void WeightInts_MatchPinnedBaseline() =>
        // Task 8.2b wave 2: Alert's `fontWeight: 0` argument was dropped (it restated
        // MeasureText's default) — the last match dies (1 -> 0).
        AssertRatchet("weight ints: fontWeight:/FontWeight= <digit>", WeightPattern, 0);

    // ── Pattern 5: 10f-class switch-arm/param literals ──────────────────────
    // Two narrow shapes: a switch-expression arm resolving to the literal `10f`, and a numeric
    // literal fed to a `fontSize:` argument. Despite the `fontSize:` half of the regex, only one
    // of the three pinned hits is an actual font size (Avatar.cs) — the other two are the
    // Badge dot-diameter and HoverCard slide-distance survivors, both brief-sanctioned. This
    // intentionally does NOT catch every hardcoded float in Controls/Builder — sibling switch
    // arms like `8f`/`12f` and unrelated geometry/premultiply floats (padding, radii, opacity
    // ramps, blur radii, etc.) are out of scope; a regex that flagged every bare float would
    // explode with noise unrelated to this narrow shape.
    private static readonly Regex FontSizePattern = new(@"=>\s*10f|fontSize:\s*\d", RegexOptions.Compiled);

    [Fact]
    public void TenFClassLiterals_MatchPinnedBaseline() =>
        // Task 8.2b wave 2: Avatar's Sm font size resolves Tokens.FontSizeCaption and the
        // HoverCard slide distance resolves Tokens.SpacingSm (10 -> 8 per overlays.md:115) —
        // 2 fewer matches (3 -> 1). The survivor is the Badge dot diameter (exempt trio).
        AssertRatchet("10f-class literals: switch-arm/fontSize params", FontSizePattern, 1);
}
