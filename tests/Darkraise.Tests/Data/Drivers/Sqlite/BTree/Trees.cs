using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Tests.Data.Drivers.Sqlite.BTree;

// Shared steps of the B-tree writing tests: records, rows in SqliteFixtures' canonical form, and the integrity check.
internal static class Trees
{
    public static readonly DatabaseLimits Limits = new();

    public static SqliteValue Text(string value) => SqliteValue.Text(Encoding.UTF8.GetBytes(value));

    public static byte[] Record(params SqliteValue[] values) => RecordWriter.Write(values, 4, Limits);

    // A row of a table whose record holds the rowid and a text, as ReadTreeAsync reads it back.
    public static byte[] Row(long rowid, string text) => Record(SqliteValue.FromInt64(rowid), Text(text));

    public static List<string> Expected(long rowid, string text) =>
        [Integer(rowid), Integer(rowid), text.Length > 64 ? Long(text) : "text:" + text];

    public static Task<List<List<string>>> ReadAsync(IPageSource source, uint root) =>
        SqliteFixtures.ReadTreeAsync(source, root, SqliteTextEncoding.Utf8);

    public static async Task AssertSoundAsync(IPageSource source, string fixture = "page-4096.db")
    {
        IntegrityReport report = await IntegrityCheck.RunAsync(source, SqliteFixtures.Shapes(fixture), CancellationToken.None);
        Assert.True(report.IsSound, string.Join("\n", report.Problems));
    }

    private static string Integer(long value) => "int:" + value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Long(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return $"text#{bytes.Length}:{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))}";
    }
}
