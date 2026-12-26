using System.Text;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Enumerating graphemes, line breaks and script runs costs at most a fixed number of steps per code unit on text
/// built against each enumerator's carried context: regional indicators, combining marks, emoji ZWJ chains, conjunct
/// chains, spaces after the characters whose rules look past them, numbers, quotation marks, brackets at the stack's
/// depth and characters with many Script_Extensions.
/// </summary>
public sealed class UnicodeScalingTests
{
    // Pinned 2026-12-18 against the worst measured: graphemes 2.0 and line breaks 2.0 (a code point is read once to
    // decide the boundary before it and once more where it starts a cluster or a unit); script runs 65.0 (a closing
    // bracket searches all 63 entries of a full stack), at most 20 elsewhere (U+0964's 21 Script_Extensions).
    private const int GraphemeSteps = 4;
    private const int LineBreakSteps = 4;
    private const int ScriptRunSteps = 80;
    private const int TargetLength = 1 << 20;

    public static TheoryData<string> Texts() =>
        [
            "regional-indicators",
            "combining-marks",
            "zwj-chains",
            "conjunct-chains",
            "spaces-after-open",
            "quotations",
            "numbers",
            "aksara",
            "unmatched-closers",
            "extensions",
            "bracketed-words",
        ];

    [Theory]
    [MemberData(nameof(Texts))]
    public void Graphemes_stay_under_the_constant(string name)
    {
        string text = Build(name);
        GraphemeEnumerator clusters = Graphemes.Enumerate(text);
        while (clusters.MoveNext()) { }
        Check(name, clusters.Steps, text.Length, GraphemeSteps);
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void Line_breaks_stay_under_the_constant(string name)
    {
        string text = Build(name);
        LineBreakEnumerator breaks = LineBreaks.Enumerate(text);
        while (breaks.MoveNext()) { }
        Check(name, breaks.Steps, text.Length, LineBreakSteps);
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void Script_runs_stay_under_the_constant(string name)
    {
        string text = Build(name);
        ScriptRunEnumerator runs = ScriptRuns.Enumerate(text);
        while (runs.MoveNext()) { }
        Check(name, runs.Steps, text.Length, ScriptRunSteps);
    }

    private static void Check(string name, long steps, int length, int constant)
    {
        double perUnit = (double)steps / length;
        Assert.True(perUnit <= constant, $"{name}: {perUnit:F2} steps per code unit over {length} units");
    }

    private static string Build(string name) =>
        name switch
        {
            "regional-indicators" => Repeat("\U0001F1E6", TargetLength),
            "combining-marks" => "a" + new string('\u0301', TargetLength),
            "zwj-chains" => Repeat("\U0001F468\u200D", TargetLength),
            // क ् क ् ...: one conjunct chain (GB9c), and Aksara units for LB28a.
            "conjunct-chains" => Repeat("\u0915\u094D", TargetLength),
            // OP SP*, ZW SP*, CL SP*, B2 SP* and a quotation mark's SP* each carried across a long run of spaces.
            "spaces-after-open" => "("
                + new string(' ', TargetLength / 4)
                + "\u200B"
                + new string(' ', TargetLength / 4)
                + ")"
                + new string(' ', TargetLength / 4)
                + "\u2014"
                + new string(' ', TargetLength / 4)
                + "\u2014",
            "quotations" => Repeat("\u201C \u201D\u00AB\u3000\u00BB\"x", TargetLength),
            "numbers" => Repeat("$(1,2.3)% -1/2 .5", TargetLength),
            // Balinese: AK VI AK VF, with U+25CC.
            "aksara" => Repeat("\u1B13\u1B44\u1B13\u1B04\u25CC\u1B44", TargetLength),
            // 63 open square brackets fill the stack; every closing parenthesis then searches all of it.
            "unmatched-closers" => new string('[', 63) + new string(')', TargetLength),
            // U+0964 and U+0640 share no script, and each lists many: every character starts a run.
            "extensions" => Repeat("\u0964\u0640", TargetLength),
            "bracketed-words" => Repeat("a (\u03B3) [\u0431] ", TargetLength),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    private static string Repeat(string unit, int length)
    {
        var builder = new StringBuilder(length + unit.Length);
        while (builder.Length < length)
            builder.Append(unit);
        return builder.ToString();
    }
}
