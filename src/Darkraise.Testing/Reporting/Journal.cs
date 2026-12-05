using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Testing.Running;

namespace Darkraise.Testing.Reporting;

// Each line is written whole by one unbuffered write, so a reader of a journal whose process died sees every finished
// event and at most one torn last line. The callers serialize every call: one buffer holds the line being built.
internal sealed class Journal : IDisposable
{
    internal const string Header = "darkraise-journal";
    internal const string Version = "1";

    private const int HeaderChunk = 64 * 1024;
    private const int LargestKeptLine = 1024 * 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly SearchValues<char> Escaped = SearchValues.Create("\\\t\n\r");

    private readonly FileStream stream;
    private ArrayBufferWriter<byte> line = new(256);

    private Journal(FileStream stream) => this.stream = stream;

    public static Journal Create(string path, IReadOnlyList<TestCase> cases)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        Journal journal = new(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 0));
        try
        {
            journal.Text(Header);
            journal.Tab().Text(Version);
            journal.Tab().Number(cases.Count);
            journal.LineEnd();
            foreach (TestCase testCase in cases)
            {
                journal.Text("case");
                journal.Tab().Text(testCase.Id);
                journal.Tab().Text(testCase.DisplayName ?? testCase.Id);
                journal.LineEnd();
                // A reader refuses a header that is not whole, so the header may reach the file in pieces.
                if (journal.line.WrittenCount >= HeaderChunk)
                    journal.Write();
            }
            journal.Write();
        }
        catch
        {
            journal.Dispose();
            throw;
        }
        return journal;
    }

    public void Start(TestCase testCase)
    {
        Text("start");
        Tab().Text(testCase.Id);
        LineEnd();
        Write();
    }

    public void End(TestResult result)
    {
        Text("end");
        Tab().Text(result.Case.Id);
        Tab().Text(Name(result.Outcome));
        Tab().Number(result.Duration.Ticks);
        Tab().Text(result.Message ?? "");
        Tab().Text(result.Output);
        LineEnd();
        Write();
    }

    public void Dispose() => stream.Dispose();

    private static string Name(TestOutcome outcome) =>
        outcome switch
        {
            TestOutcome.Passed => "Passed",
            TestOutcome.Failed => "Failed",
            TestOutcome.Skipped => "Skipped",
            TestOutcome.NotRun => "NotRun",
            _ => throw new UnreachableException(),
        };

    private void Write()
    {
        stream.Write(line.WrittenSpan);
        // One test with a very long output must not hold its buffer for the rest of the run.
        if (line.Capacity > LargestKeptLine)
            line = new ArrayBufferWriter<byte>(256);
        else
            line.ResetWrittenCount();
    }

    private Journal Tab()
    {
        line.Write("\t"u8);
        return this;
    }

    private void LineEnd() => line.Write("\n"u8);

    private void Number(long value)
    {
        Span<byte> target = line.GetSpan(20);
        value.TryFormat(target, out int written, default, CultureInfo.InvariantCulture);
        line.Advance(written);
    }

    private void Text(string text)
    {
        ReadOnlySpan<char> rest = text;
        while (true)
        {
            int at = rest.IndexOfAny(Escaped);
            // A surrogate cut off from its partner by an escape had no partner: both ways it becomes U+FFFD.
            Utf8.GetBytes(at < 0 ? rest : rest[..at], line);
            if (at < 0)
                return;
            line.Write(
                rest[at] switch
                {
                    '\\' => @"\\"u8,
                    '\t' => @"\t"u8,
                    '\n' => @"\n"u8,
                    _ => @"\r"u8,
                }
            );
            rest = rest[(at + 1)..];
        }
    }
}
