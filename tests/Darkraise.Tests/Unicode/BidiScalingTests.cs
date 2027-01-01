using System.Text;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// Resolving a paragraph and reordering it as one line costs at most a fixed number of steps per code unit on text
/// built against each pass: the weak rules' backward searches, bracket pairing at its stack's limit, nested isolates,
/// and lines that jump between the deepest level and the paragraph level.
/// </summary>
public sealed class BidiScalingTests
{
    // The bracket pass scans up to 63 open brackets for each closing one, and the other passes took 17 to 23 steps a
    // unit together when this was pinned (2026-12-18: unmatched brackets 80, every other case at most 22.5).
    private const int MaxStepsPerCodeUnit = 96;
    private const int TargetLength = 1 << 20;

    public static TheoryData<string> Cases() =>
        [
            "digits",
            "numbers",
            "unmatched-brackets",
            "pairs",
            "nested-pairs",
            "isolates",
            "deep-separators",
            "separators-in-isolates",
            "alternating",
        ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Steps_per_code_unit_stay_under_the_constant(string name)
    {
        string text = Build(name);
        long steps = 0;
        BidiParagraph paragraph = BidiParagraph.CreateCounting(text, BidiDirection.Auto, ref steps, CancellationToken.None);
        paragraph.GetVisualRunsCounting(0, text.Length, ref steps);
        double perUnit = (double)steps / text.Length;
        Assert.True(perUnit <= MaxStepsPerCodeUnit, $"{name}: {perUnit:F2} steps per code unit over {text.Length} units");
    }

    private static string Build(string name) =>
        name switch
        {
            // W2 and W7 search back from every digit to the Arabic letter at the start.
            "digits" => "\u0627" + new string('1', TargetLength),
            "numbers" => "\u0627" + Repeat("1,2.3$%4+5-", TargetLength),
            // 63 open brackets fill BD16's stack; every closing bracket then searches all of it.
            "unmatched-brackets" => new string('(', 63) + "\u05D0" + new string(']', TargetLength),
            "pairs" => Repeat("a(\u05D0)", TargetLength),
            "nested-pairs" => Repeat(new string('(', 63) + "\u05D0" + new string(')', 63), TargetLength),
            // 125 nested first-strong isolates around weak text, repeated.
            "isolates" => Repeat(new string('\u2068', 125) + "1 " + new string('\u2069', 125), TargetLength),
            // 63 RLEs reach level 125; L1 resets every tab to 0, so each line jumps between 0 and 126.
            "deep-separators" => new string('\u202B', 63) + Repeat("a\t", TargetLength),
            // The separator starts the level run that the isolate's end lies in.
            "separators-in-isolates" => Repeat("\u2066\u05D0\n\u2069", TargetLength / 8),
            "alternating" => Repeat("a\u05D0", TargetLength),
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
