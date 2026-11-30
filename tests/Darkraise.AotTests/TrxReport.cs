using System.Globalization;
using System.Text;
using System.Xml;

namespace Darkraise.Testing.Trx;

internal enum TrxOutcome
{
    Passed,
    Failed,
    NotExecuted,
}

internal sealed record TrxResult(string TestName, TrxOutcome Outcome, TimeSpan Duration, string? Message);

internal static class TrxReport
{
    private const string Namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static void Write(string path, DateTimeOffset start, DateTimeOffset finish, IReadOnlyList<TrxResult> results)
    {
        string full = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string temp = full + ".tmp";
        XmlWriterSettings settings = new() { Encoding = new UTF8Encoding(false), Indent = true };
        using (XmlWriter writer = XmlWriter.Create(temp, settings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("TestRun", Namespace);
            writer.WriteStartElement("Times", Namespace);
            writer.WriteAttributeString("start", Time(start));
            writer.WriteAttributeString("finish", Time(finish));
            writer.WriteEndElement();
            writer.WriteStartElement("Results", Namespace);
            foreach (TrxResult result in results)
            {
                writer.WriteStartElement("UnitTestResult", Namespace);
                writer.WriteAttributeString("testName", result.TestName);
                writer.WriteAttributeString("outcome", result.Outcome.ToString());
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

        File.Move(temp, full, overwrite: true);
    }

    private static string Time(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}
