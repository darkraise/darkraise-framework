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
            JournalWrite(current => current.Dispose(), close: true);
    }

    public void Banner(string banner) => WriteOutput(banner + "\n");

    public void Start(TestCase testCase)
    {
        lock (gate)
        {
            error.Write("start " + testCase.Id + "\n");
            error.Flush();
            JournalWrite(current => current.Start(testCase));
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
        lock (gate)
        {
            if (text.Length > 0)
            {
                output.Write(text.ToString());
                output.Flush();
            }
            JournalWrite(current => current.End(result));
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
    private void JournalWrite(Action<Journal> write, bool close = false)
    {
        if (journal is not { } current)
            return;
        try
        {
            write(current);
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
