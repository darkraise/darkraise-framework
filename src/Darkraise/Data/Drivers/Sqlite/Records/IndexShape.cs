using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

[Experimental("DRDATA001")]
internal readonly record struct IndexColumn(SqliteCollation Collation, bool Descending);

// How an index tree orders its keys (D10): a collation and direction per declared column. The columns after them (the
// rowid of an ordinary index) compare BINARY ascending.
[Experimental("DRDATA001")]
internal sealed class IndexShape(IReadOnlyList<IndexColumn> columns)
{
    public static IndexShape Binary { get; } = new([]);

    public IReadOnlyList<IndexColumn> Columns { get; } = columns;

    public IndexColumn this[int index] => index < Columns.Count ? Columns[index] : default;
}
