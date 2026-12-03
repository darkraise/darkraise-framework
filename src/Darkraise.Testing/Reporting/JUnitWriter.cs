using System.Globalization;
using Darkraise.Testing.Running;

namespace Darkraise.Testing.Reporting;

internal static class JUnitWriter
{
    public static void Write(
        string path,
        string programName,
        DateTimeOffset start,
        DateTimeOffset finish,
        IReadOnlyList<TestResult> results
    ) =>
        ReportFile.Write(
            path,
            writer =>
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("testsuite");
                writer.WriteAttributeString("name", XmlText.Clean(programName));
                writer.WriteAttributeString("tests", Count(results.Count));
                writer.WriteAttributeString("failures", Count(results.Count(result => result.Outcome == TestOutcome.Failed)));
                writer.WriteAttributeString(
                    "skipped",
                    Count(results.Count(result => result.Outcome is TestOutcome.Skipped or TestOutcome.NotRun))
                );
                writer.WriteAttributeString("time", Seconds(finish - start));
                foreach (TestResult result in results)
                {
                    writer.WriteStartElement("testcase");
                    writer.WriteAttributeString("name", XmlText.Clean(result.Case.DisplayName ?? result.Case.Id));
                    writer.WriteAttributeString("classname", XmlText.Clean(result.Case.Group ?? ""));
                    writer.WriteAttributeString("time", Seconds(result.Duration));
                    string message = XmlText.Clean(result.Message ?? "");
                    switch (result.Outcome)
                    {
                        case TestOutcome.Failed:
                            writer.WriteStartElement("failure");
                            writer.WriteAttributeString("message", FirstLine(message));
                            writer.WriteString(message);
                            writer.WriteEndElement();
                            break;
                        case TestOutcome.Skipped or TestOutcome.NotRun:
                            writer.WriteStartElement("skipped");
                            writer.WriteAttributeString("message", message);
                            writer.WriteEndElement();
                            break;
                    }
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        );

    private static string FirstLine(string message)
    {
        int end = message.IndexOf('\n', StringComparison.Ordinal);
        string line = end < 0 ? message : message[..end];
        return line.EndsWith('\r') ? line[..^1] : line;
    }

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);

    private static string Seconds(TimeSpan duration) =>
        Math.Max(0, duration.TotalSeconds).ToString("0.000", CultureInfo.InvariantCulture);
}
