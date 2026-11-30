using System.Globalization;
using System.Text;
using Darkraise.Testing.Running;

namespace Darkraise.Testing.Reporting;

// Each line is written whole and flushed at once, so a reader of a journal whose process died sees every finished
// event and at most one torn last line.
internal sealed class Journal : IDisposable
{
    internal const string Header = "darkraise-journal";
    internal const string Version = "1";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly FileStream stream;

    private Journal(FileStream stream) => this.stream = stream;

    public static Journal Create(string path, IReadOnlyList<TestCase> cases)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        Journal journal = new(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read));
        try
        {
            StringBuilder header = new();
            header.Append(Line(Header, Version, cases.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (TestCase testCase in cases)
                header.Append(Line("case", testCase.Id, testCase.DisplayName ?? testCase.Id));
            journal.Write(header.ToString());
        }
        catch
        {
            journal.Dispose();
            throw;
        }
        return journal;
    }

    public void Start(TestCase testCase) => Write(Line("start", testCase.Id));

    public void End(TestResult result) =>
        Write(
            Line(
                "end",
                result.Case.Id,
                result.Outcome.ToString(),
                result.Duration.Ticks.ToString(CultureInfo.InvariantCulture),
                result.Message ?? "",
                result.Output
            )
        );

    public void Dispose() => stream.Dispose();

    private void Write(string text)
    {
        stream.Write(Utf8.GetBytes(text));
        stream.Flush();
    }

    private static string Line(params string[] fields)
    {
        StringBuilder line = new();
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0)
                line.Append('\t');
            foreach (char c in fields[i])
            {
                _ = c switch
                {
                    '\\' => line.Append(@"\\"),
                    '\t' => line.Append(@"\t"),
                    '\n' => line.Append(@"\n"),
                    '\r' => line.Append(@"\r"),
                    _ => line.Append(c),
                };
            }
        }
        return line.Append('\n').ToString();
    }
}
