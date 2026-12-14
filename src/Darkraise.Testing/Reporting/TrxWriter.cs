using System.Globalization;
using System.Text;
using System.Xml;
using Darkraise.Testing.Running;

namespace Darkraise.Testing.Reporting;

internal static class TrxWriter
{
    private const string Namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static void Write(string path, DateTimeOffset start, DateTimeOffset finish, IReadOnlyList<TestResult> results) =>
        ReportFile.Write(
            path,
            writer =>
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("TestRun", Namespace);
                writer.WriteStartElement("Times", Namespace);
                writer.WriteAttributeString("start", Time(start));
                writer.WriteAttributeString("finish", Time(finish));
                writer.WriteEndElement();
                writer.WriteStartElement("Results", Namespace);
                foreach (TestResult result in results)
                {
                    writer.WriteStartElement("UnitTestResult", Namespace);
                    writer.WriteAttributeString("testName", XmlText.Clean(result.Case.DisplayName ?? result.Case.Id));
                    writer.WriteAttributeString("outcome", Outcome(result.Outcome));
                    writer.WriteAttributeString(
                        "duration",
                        result.Duration.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture)
                    );
                    if (result.Output.Length > 0 || result.Message is not null)
                    {
                        writer.WriteStartElement("Output", Namespace);
                        if (result.Output.Length > 0)
                            writer.WriteElementString("StdOut", Namespace, XmlText.Clean(result.Output));
                        if (result.Message is not null)
                        {
                            writer.WriteStartElement("ErrorInfo", Namespace);
                            writer.WriteElementString("Message", Namespace, XmlText.Clean(result.Message));
                            writer.WriteEndElement();
                        }
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        );

    private static string Outcome(TestOutcome outcome) =>
        outcome switch
        {
            TestOutcome.Passed => "Passed",
            TestOutcome.Failed => "Failed",
            _ => "NotExecuted",
        };

    private static string Time(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}

// A report is written beside its target and renamed over it, so a reader never sees half a report.
internal static class ReportFile
{
    public static void Write(string path, Action<XmlWriter> write)
    {
        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full) ?? throw new IOException("A report path must name a file.");
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, Path.GetRandomFileName());
        XmlWriterSettings settings = new() { Encoding = new UTF8Encoding(false), Indent = true };
        // Only clean up a file we created. A name collision must leave the existing file intact.
        FileStream stream = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (XmlWriter writer = XmlWriter.Create(stream, settings))
                write(writer);
            File.Move(temp, full, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}

// Test output may hold characters XML 1.0 cannot carry (a terminal colour escape, a NUL); each becomes U+FFFD
// instead of failing the whole report.
internal static class XmlText
{
    public static string Clean(string text)
    {
        StringBuilder? clean = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            int width =
                XmlConvert.IsXmlChar(c) ? 1
                : i + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[i + 1], c) ? 2
                : 0;
            if (width == 0)
                (clean ??= new StringBuilder(text, 0, i, text.Length)).Append('�');
            else
                clean?.Append(text, i, width);
            i += Math.Max(width, 1) - 1;
        }
        return clean?.ToString() ?? text;
    }
}
