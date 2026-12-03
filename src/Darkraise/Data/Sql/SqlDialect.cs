using System.Diagnostics.CodeAnalysis;
using System.Text;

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

    /// <summary>The <see cref="DateTimeKind"/> a <see cref="DateTime"/> written to a column of <paramref name="storeType"/> must have.</summary>
    public abstract DateTimeKind DateTimeKindOf(string storeType);

    /// <summary>The text of an insert: <c>DEFAULT VALUES</c> when no column is written.</summary>
    public string Generate(InsertStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("INSERT INTO ").Append(Table(statement.Table));
        if (statement.Written.Count == 0)
        {
            text.Append(" DEFAULT VALUES");
        }
        else
        {
            text.Append(" (");
            for (int i = 0; i < statement.Written.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Quote(statement.Written[i].Name));
            text.Append(") VALUES (");
            for (int i = 0; i < statement.Written.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Parameter(statement.Written[i], i + 1));
            text.Append(')');
        }

        return AppendReturning(text, statement.Returning).ToString();
    }

    /// <summary>The text of an update; the set columns' parameters come first, then the key's.</summary>
    public string Generate(UpdateStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("UPDATE ").Append(Table(statement.Table)).Append(" SET ");
        for (int i = 0; i < statement.Set.Count; i++)
        {
            text.Append(i == 0 ? "" : ", ")
                .Append(Quote(statement.Set[i].Name))
                .Append(" = ")
                .Append(Parameter(statement.Set[i], i + 1));
        }

        AppendWhere(text, statement.Key, statement.Set.Count);
        return AppendReturning(text, statement.Returning).ToString();
    }

    /// <summary>The text of a delete.</summary>
    public string Generate(DeleteStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("DELETE FROM ").Append(Table(statement.Table));
        return AppendWhere(text, statement.Key, 0).ToString();
    }

    /// <summary>The text of a select by key.</summary>
    public string Generate(SelectByKeyStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("SELECT ");
        for (int i = 0; i < statement.Columns.Count; i++)
            text.Append(i == 0 ? "" : ", ").Append(SelectColumn(statement.Columns[i]));
        text.Append(" FROM ").Append(Table(statement.Table));
        return AppendWhere(text, statement.Key, 0).ToString();
    }

    private string Parameter(SqlColumn column, int ordinal) => Placeholder(ordinal) + ParameterCast(column);

    private StringBuilder AppendWhere(StringBuilder text, IReadOnlyList<SqlColumn> key, int parametersBefore)
    {
        text.Append(" WHERE ");
        for (int i = 0; i < key.Count; i++)
        {
            text.Append(i == 0 ? "" : " AND ")
                .Append(Quote(key[i].Name))
                .Append(" = ")
                .Append(Parameter(key[i], parametersBefore + i + 1));
        }

        return text;
    }

    private StringBuilder AppendReturning(StringBuilder text, IReadOnlyList<SqlColumn> returning)
    {
        for (int i = 0; i < returning.Count; i++)
            text.Append(i == 0 ? " RETURNING " : ", ").Append(SelectColumn(returning[i]));
        return text;
    }
}
