using System.Text;

namespace Darkraise.Assets.Sweep;

/// <summary>What a sweep prints and how it exits.</summary>
internal static class SweepReport
{
    /// <summary>1 when a file crashed or hung its reader, 0 otherwise: a file its reader refused is not a fault.</summary>
    public static int ExitCode(IReadOnlyList<SweepResult> results) =>
        results.Any(result => result.Outcome is SweepOutcome.Crashed or SweepOutcome.Hung) ? 1 : 0;

    /// <summary>Writes the counts per format, with the files that did not load grouped by reason.</summary>
    public static void Write(TextWriter writer, IReadOnlyList<SweepResult> results)
    {
        foreach (var format in results.GroupBy(result => result.Item.Format).OrderBy(group => SweepFormats.IndexOf(group.Key)))
        {
            Line(writer, $"{format.Key}: {Counts(format)}");
            var reasons = format
                .Where(result => result.Outcome != SweepOutcome.Ok)
                .GroupBy(result => (result.Outcome, Reason: Group(result)))
                .OrderBy(group => group.Key.Outcome)
                .ThenByDescending(group => group.Count())
                .ThenBy(group => group.Key.Reason, StringComparer.Ordinal);
            foreach (var reason in reasons)
            {
                Line(writer, $"  {Name(reason.Key.Outcome)} {reason.Count()}: {reason.Key.Reason}");
                Line(writer, $"    first: {reason.First().Item.Path}");
            }
        }

        Line(writer, $"total: {Counts(results)}");
    }

    /// <summary>Writes one line per file that did not load: outcome, format, path and its own reason.</summary>
    public static void WriteFailures(TextWriter writer, IReadOnlyList<SweepResult> results)
    {
        foreach (SweepResult result in results.Where(result => result.Outcome != SweepOutcome.Ok))
            Line(writer, $"{Name(result.Outcome)}\t{result.Item.Format}\t{result.Item.Path}\t{result.Reason}");
    }

    private static string Counts(IEnumerable<SweepResult> results)
    {
        int[] counts = new int[4];
        foreach (SweepResult result in results)
            counts[(int)result.Outcome]++;
        return $"{counts[(int)SweepOutcome.Ok]} ok, {counts[(int)SweepOutcome.Failed]} failed, "
            + $"{counts[(int)SweepOutcome.Crashed]} crashed, {counts[(int)SweepOutcome.Hung]} hung";
    }

    // Two files fail for one reason when their reasons differ only in numbers or in the file's own path.
    private static string Group(SweepResult result)
    {
        var text = new StringBuilder();
        foreach (char character in result.Reason.Replace(result.Item.Path, "<path>", StringComparison.Ordinal))
        {
            if (!char.IsAsciiDigit(character))
                text.Append(character);
            else if (text.Length == 0 || text[^1] != '#')
                text.Append('#');
        }

        return text.ToString();
    }

    private static string Name(SweepOutcome outcome) =>
        outcome switch
        {
            SweepOutcome.Ok => Worker.Ok,
            SweepOutcome.Failed => Worker.Failed,
            SweepOutcome.Crashed => Worker.Crashed,
            _ => "hung",
        };

    private static void Line(TextWriter writer, string text)
    {
        writer.Write(text);
        writer.Write('\n');
    }
}
