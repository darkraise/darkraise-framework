using System.Globalization;
using System.Text;
using Darkraise.Testing.Reporting;

namespace Darkraise.Testing.Running;

// Every write to either writer and to the journal goes through one lock, one whole event at a time, so the lines of
// two events never interleave.
internal sealed class RunWriter(TextWriter output, TextWriter error, bool verbose, string programName)
{
    private readonly Lock gate = new();
    private Journal? journal;
    private string? journalPath;
    private string? writeFailure;

    public bool WriteFailed => WriteFailure is not null;

    // The first failure, without the program name the error line carries.
    public string? WriteFailure
    {
        get
        {
            lock (gate)
                return writeFailure;
        }
    }

    public bool OpenJournal(string path, IReadOnlyList<TestCase> cases)
    {
        lock (gate)
        {
            try
            {
                journal = Journal.Create(path, cases);
                journalPath = path;
                return true;
            }
            catch (Exception exception) when (IsWriteFailure(exception))
            {
                ReportWriteFailure(path, exception);
                return false;
            }
        }
    }

    public void CloseJournal()
    {
        lock (gate)
            JournalWrite(static (current, _) => current.Dispose(), 0, close: true);
    }

    public void Banner(string banner) => WriteOutput(banner + "\n");

    public void Start(TestCase testCase)
    {
        lock (gate)
        {
            error.Write("start " + testCase.Id + "\n");
            error.Flush();
            JournalWrite(static (current, started) => current.Start(started), testCase);
        }
    }

    public void End(TestResult result)
    {
        if (!verbose && result.Outcome == TestOutcome.Passed && journal is null)
            return;
        string? text = EndLines(result);
        lock (gate)
        {
            if (text is not null)
            {
                output.Write(text);
                output.Flush();
            }
            JournalWrite(static (current, ended) => current.End(ended), result);
        }
    }

    private string? EndLines(TestResult result)
    {
        string name = result.Case.DisplayName ?? result.Case.Id;
        switch (result.Outcome)
        {
            case TestOutcome.Passed when verbose:
                return "pass " + name + " " + Seconds(result.Duration) + " s\n";
            case TestOutcome.Failed:
                StringBuilder text = new();
                text.Append("FAIL ").Append(name).Append(' ').Append(Seconds(result.Duration)).Append(" s\n");
                foreach (string line in (result.Message ?? "").Split('\n'))
                    text.Append("  ").Append(line.EndsWith('\r') ? line[..^1] : line).Append('\n');
                return text.ToString();
            case TestOutcome.Skipped:
                return "skip " + name + ": " + result.Message + "\n";
            default:
                return null;
        }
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

    // Writes the error line of a file the run could not write (C4, C5) and marks the run's writes as failed.
    public void ReportWriteFailure(string path, Exception exception)
    {
        lock (gate)
        {
            string text = "cannot write " + path + ": " + exception.Message;
            writeFailure ??= text;
            error.Write(programName + ": " + text + "\n");
            error.Flush();
        }
    }

    public static bool IsWriteFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static string Seconds(TimeSpan duration) => duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture);

    // Called under the lock. A journal that fails after its header is reported once and dropped; the run goes on.
    private void JournalWrite<TState>(Action<Journal, TState> write, TState state, bool close = false)
    {
        if (journal is not { } current)
            return;
        try
        {
            write(current, state);
            if (close)
                journal = null;
        }
        catch (Exception exception) when (IsWriteFailure(exception))
        {
            journal = null;
            try
            {
                current.Dispose();
            }
            catch (Exception disposal) when (IsWriteFailure(disposal)) { }
            ReportWriteFailure(journalPath!, exception);
        }
    }

    private void WriteOutput(string text)
    {
        lock (gate)
        {
            output.Write(text);
            output.Flush();
        }
    }
}
