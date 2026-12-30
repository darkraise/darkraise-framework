using System.Text.RegularExpressions;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Data.Drivers.Sqlite;

// D16: a file that says it follows one of SQLite's source files opens with the origin header, whose form
// PortedFileHeaderTests checks.
public sealed partial class OriginHeaderTests
{
    [Fact]
    public void A_file_that_cites_a_SQLite_source_file_opens_with_its_origin()
    {
        string folder = Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise", "Data", "Drivers", "Sqlite");
        string[] citing =
        [
            .. Directory
                .EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
                .Where(file => SourceFile().IsMatch(File.ReadAllText(file))),
        ];

        Assert.NotEmpty(citing);
        Assert.All(
            citing,
            file => Assert.StartsWith("// Origin: https://sqlite.org/src/", File.ReadAllText(file), StringComparison.Ordinal)
        );
    }

    [GeneratedRegex(@"\b\w+\.c\b")]
    private static partial Regex SourceFile();
}
