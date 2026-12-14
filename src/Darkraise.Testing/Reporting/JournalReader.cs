using System.Globalization;
using System.Text;
using Darkraise.Testing.Running;

namespace Darkraise.Testing.Reporting;

/// <summary>
/// The cases a journal's header lists and one result per case, in the header's order; <c>Complete</c> is false when
/// a case has no <c>end</c> line.
/// </summary>
internal sealed record JournalContents(IReadOnlyList<TestCase> Cases, IReadOnlyList<TestResult> Results, bool Complete);

internal static class JournalReader
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is not a journal, or a complete line is malformed.</exception>
    public static JournalContents Read(string path)
    {
        List<string[]> lines = ReadLines(path);
        if (lines.Count == 0 || lines[0] is not [Journal.Header, Journal.Version, string countText])
            throw new InvalidDataException("the first line is not a journal header");
        if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || lines.Count <= count)
            throw new InvalidDataException("the journal's header is incomplete");

        List<TestCase> cases = new(count);
        Dictionary<string, int> indexes = new(StringComparer.Ordinal);
        for (int i = 1; i <= count; i++)
        {
            if (lines[i] is not ["case", string id, string displayName] || !indexes.TryAdd(id, i - 1))
                throw new InvalidDataException($"line {i + 1} is not a case of the header");
            cases.Add(
                new TestCase
                {
                    Id = id,
                    DisplayName = displayName,
                    Body = static _ => ValueTask.CompletedTask,
                }
            );
        }

        bool[] started = new bool[count];
        TestResult?[] ended = new TestResult?[count];
        for (int i = count + 1; i < lines.Count; i++)
        {
            switch (lines[i])
            {
                case ["start", string id]:
                    int start = IndexOf(id, i);
                    if (started[start] || ended[start] is not null)
                        throw new InvalidDataException($"line {i + 1} starts a case already started or ended");
                    started[start] = true;
                    break;
                case ["end", string id, string outcome, string ticks, string message, string output]:
                    int index = IndexOf(id, i);
                    if (ended[index] is not null)
                        throw new InvalidDataException($"line {i + 1} ends a case twice");
                    TestOutcome state = ParseOutcome(outcome, i);
                    if (!started[index] && state is TestOutcome.Passed or TestOutcome.Failed)
                        throw new InvalidDataException($"line {i + 1} reports a result for a case that never started");
                    if (!long.TryParse(ticks, NumberStyles.None, CultureInfo.InvariantCulture, out long duration))
                        throw new InvalidDataException($"line {i + 1} has no duration");
                    ended[index] = new TestResult(
                        cases[index],
                        state,
                        TimeSpan.FromTicks(duration),
                        message.Length == 0 ? null : message,
                        output
                    );
                    break;
                default:
                    throw new InvalidDataException($"line {i + 1} is not a journal event");
            }
        }

        TestResult[] results = new TestResult[count];
        for (int i = 0; i < count; i++)
        {
            results[i] =
                ended[i]
                ?? (
                    started[i]
                        ? new(cases[i], TestOutcome.Failed, TimeSpan.Zero, "the process ended while this test was running", "")
                        : new(cases[i], TestOutcome.NotRun, TimeSpan.Zero, "the process ended before this test started", "")
                );
        }
        return new JournalContents(cases, results, Array.TrueForAll(ended, result => result is not null));

        int IndexOf(string id, int line) =>
            indexes.TryGetValue(id, out int index)
                ? index
                : throw new InvalidDataException($"line {line + 1} names a case the header does not list");
    }

    // The writer may still be appending, so the file is opened with write sharing, and a last line with no line end
    // is one it had not finished: it is ignored.
    private static List<string[]> ReadLines(string path)
    {
        byte[] bytes;
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (MemoryStream copy = new())
        {
            stream.CopyTo(copy);
            bytes = copy.ToArray();
        }

        List<string[]> lines = [];
        int start = 0;
        for (int end = Array.IndexOf(bytes, (byte)'\n'); end >= 0; end = Array.IndexOf(bytes, (byte)'\n', start))
        {
            string text;
            try
            {
                text = Utf8.GetString(bytes, start, end - start);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException($"line {lines.Count + 1} is not UTF-8", exception);
            }
            string[] fields = text.Split('\t');
            for (int i = 0; i < fields.Length; i++)
                fields[i] = Unescape(fields[i], lines.Count);
            lines.Add(fields);
            start = end + 1;
        }
        return lines;
    }

    private static string Unescape(string field, int line)
    {
        if (!field.Contains('\\', StringComparison.Ordinal))
            return field;
        StringBuilder text = new(field.Length);
        for (int i = 0; i < field.Length; i++)
        {
            if (field[i] != '\\')
            {
                text.Append(field[i]);
                continue;
            }
            text.Append(
                ++i < field.Length
                    ? field[i] switch
                    {
                        '\\' => '\\',
                        't' => '\t',
                        'n' => '\n',
                        'r' => '\r',
                        _ => throw new InvalidDataException($"line {line + 1} has an unknown escape"),
                    }
                    : throw new InvalidDataException($"line {line + 1} ends in an escape")
            );
        }
        return text.ToString();
    }

    private static TestOutcome ParseOutcome(string text, int line) =>
        text switch
        {
            "Passed" => TestOutcome.Passed,
            "Failed" => TestOutcome.Failed,
            "Skipped" => TestOutcome.Skipped,
            "NotRun" => TestOutcome.NotRun,
            _ => throw new InvalidDataException($"line {line + 1} has an unknown outcome"),
        };
}
