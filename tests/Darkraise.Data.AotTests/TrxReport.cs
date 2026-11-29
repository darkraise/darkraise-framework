using System.Globalization;
using System.Text;
using System.Xml;

namespace Darkraise.Data.AotTests;

internal static class TrxReport
{
    private const string Namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    /// <summary>Writes the results next to <paramref name="path"/> first and moves them over it, so a reader never sees half a file.</summary>
    public static void Write(string path, DateTimeOffset start, DateTimeOffset finish, IReadOnlyList<SuiteResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string temporary = path + ".tmp";
        XmlWriterSettings settings = new() { Indent = true, Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false) };
        using (XmlWriter writer = XmlWriter.Create(temporary, settings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("TestRun", Namespace);

            writer.WriteStartElement("Times", Namespace);
            writer.WriteAttributeString("start", Time(start));
            writer.WriteAttributeString("finish", Time(finish));
            writer.WriteEndElement();

            writer.WriteStartElement("Results", Namespace);
            foreach (SuiteResult result in results)
            {
                writer.WriteStartElement("UnitTestResult", Namespace);
                writer.WriteAttributeString("testName", result.Name);
                writer.WriteAttributeString("outcome", Outcome(result.Outcome));
                writer.WriteAttributeString(
                    "duration",
                    result.Duration.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture)
                );
                if (result.Message is not null)
                {
                    writer.WriteStartElement("Output", Namespace);
                    writer.WriteStartElement("ErrorInfo", Namespace);
                    writer.WriteElementString("Message", Namespace, result.Message);
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement();

            writer.WriteEndElement();
            writer.WriteEndDocument();
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static string Time(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

    private static string Outcome(SuiteOutcome outcome) =>
        outcome switch
        {
            SuiteOutcome.Passed => "Passed",
            SuiteOutcome.Failed => "Failed",
            _ => "NotExecuted",
        };
}
