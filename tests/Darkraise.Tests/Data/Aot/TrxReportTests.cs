using System.Xml.Linq;
using Darkraise.Data.AotTests;
using Xunit;

namespace Darkraise.Tests.Data.Aot;

public sealed class TrxReportTests
{
    [Fact]
    public void The_fixed_results_equal_the_committed_file()
    {
        string directory = Path.Combine(Path.GetTempPath(), "darkraise-trx-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(directory, "data-aot.trx");
            DateTimeOffset start = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

            TrxReport.Write(
                path,
                start,
                start.AddSeconds(7),
                [
                    new SuiteResult("Announcement_is_usable", SuiteOutcome.Passed, TimeSpan.FromSeconds(0.25), null),
                    new SuiteResult(
                        "Server_answers_its_opening_exchange(mysql-8.4)",
                        SuiteOutcome.Failed,
                        TimeSpan.FromSeconds(5),
                        "mysql-8.4: no answer within 5000 ms\nsecond line"
                    ),
                    new SuiteResult(
                        "Behaviour_suite",
                        SuiteOutcome.Skipped,
                        TimeSpan.Zero,
                        "no database server announced (DARKRAISE_DATA_SERVERS)"
                    ),
                ]
            );

            XDocument expected = XDocument.Load(
                Path.Combine(RepositoryRoot(), "tools", "tests", "fixtures", "trx", "data-aot.trx")
            );
            XDocument written = XDocument.Load(path);
            Assert.True(XNode.DeepEquals(expected, written), written.ToString());
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Characters_xml_forbids_are_written_as_escapes()
    {
        string directory = Path.Combine(Path.GetTempPath(), "darkraise-trx-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(directory, "data-aot.trx");
            DateTimeOffset start = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

            TrxReport.Write(
                path,
                start,
                start,
                [new SuiteResult("Round_trip(\u0001)", SuiteOutcome.Failed, TimeSpan.Zero, "expected a\u0001b, actual 😀 \uD800")]
            );

            XNamespace trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            XElement result = Assert.Single(XDocument.Load(path).Descendants(trx + "UnitTestResult"));
            Assert.Equal("Round_trip(\\u0001)", (string?)result.Attribute("testName"));
            Assert.Equal("expected a\\u0001b, actual 😀 \\uD800", result.Descendants(trx + "Message").Single().Value);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }
}
