using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Sql;

/// <summary>Turns statement descriptions into a database's SQL text.</summary>
[Experimental("DRDATA001")]
internal abstract class SqlDialect
{
    /// <summary>The identifier quoted, an embedded quote doubled.</summary>
    public abstract string Quote(string identifier);

    /// <summary>The table's quoted name, schema-qualified when it has a schema.</summary>
    public string Table(SqlTable table) =>
        table.Schema is null ? Quote(table.Name) : Quote(table.Schema) + "." + Quote(table.Name);

    /// <summary>The placeholder of the parameter at <paramref name="ordinal"/>, counted from 1.</summary>
    public abstract string Placeholder(int ordinal);

    /// <summary>The cast written after a parameter of <paramref name="column"/>: empty, or one to the column's type.</summary>
    public abstract string ParameterCast(SqlColumn column);

    /// <summary>The column as a select list or returning list names it, cast when its kind cannot read its store type.</summary>
    public abstract string SelectColumn(SqlColumn column);

    /// <summary>The text of an insert.</summary>
    public string Generate(InsertStatement statement) => throw new NotImplementedException();

    /// <summary>The text of an update.</summary>
    public string Generate(UpdateStatement statement) => throw new NotImplementedException();

    /// <summary>The text of a delete.</summary>
    public string Generate(DeleteStatement statement) => throw new NotImplementedException();

    /// <summary>The text of a select by key.</summary>
    public string Generate(SelectByKeyStatement statement) => throw new NotImplementedException();
}
