using System.Globalization;
using System.Text;

namespace Darkraise.Testing.Running;

// Every write to either writer goes through one lock, one whole event at a time, so the lines of two events never
// interleave.
internal sealed class RunWriter(TextWriter output, TextWriter error, bool verbose)
{
    private readonly Lock gate = new();

    public void Banner(string banner) => WriteOutput(banner + "\n");

    public void Start(TestCase testCase)
    {
        lock (gate)
        {
            error.Write("start " + testCase.Id + "\n");
            error.Flush();
        }
    }

    public void End(TestResult result)
    {
        string name = result.Case.DisplayName ?? result.Case.Id;
        StringBuilder text = new();
        switch (result.Outcome)
        {
            case TestOutcome.Passed when verbose:
                text.Append("pass ").Append(name).Append(' ').Append(Seconds(result.Duration)).Append(" s\n");
                break;
            case TestOutcome.Failed:
                text.Append("FAIL ").Append(name).Append(' ').Append(Seconds(result.Duration)).Append(" s\n");
                foreach (string line in (result.Message ?? "").Split('\n'))
                    text.Append("  ").Append(line.EndsWith('\r') ? line[..^1] : line).Append('\n');
                break;
            case TestOutcome.Skipped:
                text.Append("skip ").Append(name).Append(": ").Append(result.Message).Append('\n');
                break;
        }
        if (text.Length > 0)
            WriteOutput(text.ToString());
    }

    public void Result(int passed, int failed, int skipped, int notRun)
    {
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"result: {passed} passed, {failed} failed");
        if (skipped > 0)
            text.Append(CultureInfo.InvariantCulture, $", {skipped} skipped");
        if (notRun > 0)
            text.Append(CultureInfo.InvariantCulture, $", {notRun} not run");
        WriteOutput(text.Append('\n').ToString());
    }

    private static string Seconds(TimeSpan duration) => duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);

    private void WriteOutput(string text)
    {
        lock (gate)
        {
            output.Write(text);
            output.Flush();
        }
    }
}
