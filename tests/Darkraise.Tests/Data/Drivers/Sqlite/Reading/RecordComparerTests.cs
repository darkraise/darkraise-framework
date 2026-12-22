using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Reading;

// D10's NOCASE as SQLite's nocaseCollatingFunc has it: bytes folded in ASCII up to the first difference or the first
// NUL both texts share, then the shorter text first.
public sealed class RecordComparerTests
{
    [Theory]
    [InlineData("abc", "ABD", -1)]
    [InlineData("abc", "ABC", 0)]
    [InlineData("a\0b", "A\0c", 0)]
    [InlineData("a\0z", "a\0bc", -1)]
    [InlineData("a", "a\0", -1)]
    [InlineData("a\0", "ab", -1)]
    [InlineData("b\0a", "a\0b", 1)]
    [InlineData("É", "é", -1)]
    public void Nocase_compares_up_to_a_shared_nul(string left, string right, int expected)
    {
        var shape = new IndexShape([new IndexColumn(SqliteCollation.NoCase, false)]);

        int order = RecordComparer.Compare(Parse(left), Parse(right), shape, SqliteTextEncoding.Utf8);

        Assert.Equal(expected, Math.Sign(order));
    }

    private static RecordView Parse(string text)
    {
        var limits = new DatabaseLimits();
        return RecordView.Parse(RecordWriter.Write([SqliteValue.Text(Encoding.UTF8.GetBytes(text))], 4, limits), limits);
    }
}
