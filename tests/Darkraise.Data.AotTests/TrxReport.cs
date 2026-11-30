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
                writer.WriteAttributeString("testName", Text(result.Name));
                writer.WriteAttributeString("outcome", Outcome(result.Outcome));
                writer.WriteAttributeString(
                    "duration",
                    result.Duration.ToString(@"hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture)
                );
                if (result.Message is not null)
                {
                    writer.WriteStartElement("Output", Namespace);
                    writer.WriteStartElement("ErrorInfo", Namespace);
                    writer.WriteElementString("Message", Namespace, Text(result.Message));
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

    // A message can carry bytes a server sent; XmlWriter throws on a character XML forbids, which would stop every later write.
    private static string Text(string value)
    {
        StringBuilder? builder = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (XmlConvert.IsXmlChar(c))
            {
                builder?.Append(c);
                continue;
            }
            if (i + 1 < value.Length && XmlConvert.IsXmlSurrogatePair(value[i + 1], c))
            {
                builder?.Append(c).Append(value[i + 1]);
                i++;
                continue;
            }
            builder ??= new StringBuilder(value.Length + 8).Append(value, 0, i);
            builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
        }
        return builder?.ToString() ?? value;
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
