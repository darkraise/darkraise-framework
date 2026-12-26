using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>A table, schema-qualified when <see cref="Schema"/> is set.</summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlTable(string? Schema, string Name);

/// <summary>A column with the store type the model gives it and the kind its binder writes.</summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlColumn(string Name, string StoreType, ScalarKind Kind)
{
    /// <summary>The collation the model gives the column; null when it names none.</summary>
    public string? Collation { get; init; }
}

/// <summary>An insert of <see cref="Written"/>, returning <see cref="Returning"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record InsertStatement(SqlTable Table, IReadOnlyList<SqlColumn> Written, IReadOnlyList<SqlColumn> Returning)
{
    /// <summary>
    /// The table's key, each column written or returned; read only when <see cref="HasTriggers"/> is true.
    /// </summary>
    public IReadOnlyList<SqlColumn> Key { get; init; } = [];

    /// <summary>Whether the model declares triggers on the table, so the returned values are read after they ran.</summary>
    public bool HasTriggers { get; init; }

    /// <summary>The column of <see cref="Written"/> the model has the database number itself; null when none is written.</summary>
    public string? WrittenIdentity { get; init; }
}

/// <summary>
/// A concurrency token a save checks: <see cref="Nullable"/> compares with <c>IS NOT DISTINCT FROM</c>, so a NULL the
/// entry read matches a NULL row.
/// </summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlTokenColumn(SqlColumn Column, bool Nullable);

/// <summary>An update of <see cref="Set"/> on the row of <see cref="Key"/>, returning <see cref="Returning"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record UpdateStatement(
    SqlTable Table,
    IReadOnlyList<SqlColumn> Set,
    IReadOnlyList<SqlColumn> Key,
    IReadOnlyList<SqlColumn> Returning
)
{
    /// <summary>The tokens checked after the key, each with a parameter after the key's.</summary>
    public IReadOnlyList<SqlTokenColumn> Tokens { get; init; } = [];

    /// <summary>Whether the model declares triggers on the table, as in <see cref="InsertStatement.HasTriggers"/>.</summary>
    public bool HasTriggers { get; init; }
}

/// <summary>A delete of the row of <see cref="Key"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record DeleteStatement(SqlTable Table, IReadOnlyList<SqlColumn> Key)
{
    /// <summary>The tokens checked after the key, each with a parameter after the key's.</summary>
    public IReadOnlyList<SqlTokenColumn> Tokens { get; init; } = [];
}

/// <summary>A select of <see cref="Columns"/> from the row of <see cref="Key"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record SelectByKeyStatement(SqlTable Table, IReadOnlyList<SqlColumn> Columns, IReadOnlyList<SqlColumn> Key);

/// <summary>
/// A select of <see cref="Columns"/> from the row a save's statement just wrote, for a database that reads nothing back in
/// the writing statement: the row of <see cref="Key"/>'s parameters, or, with <see cref="InsertedKey"/>, the row whose sole
/// key column holds the key the session's last insert generated.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record ReadBackStatement(
    SqlTable Table,
    IReadOnlyList<SqlColumn> Columns,
    IReadOnlyList<SqlColumn> Key,
    bool InsertedKey
);

/// <summary>
/// One statement of a chained save (spec §3.5): its own text with placeholders <c>$1</c>…, the parameter of each, the
/// parameters that take an earlier member's read-back value in place of their own, and the columns it reads back.
/// </summary>
/// <param name="Statement">The member's text as the dialect generates it alone.</param>
/// <param name="Parameters">The parameter of each placeholder, in placeholder order.</param>
/// <param name="References">
/// Each parameter (by position) that reads column <c>SourceColumn</c> of <c>SourceMember</c>'s read-back list instead.
/// </param>
/// <param name="ReadBackColumns">The names of the columns the member reads back, in the order of its RETURNING list.</param>
/// <param name="IsInsert">Whether the member is an insert, which takes its referenced values from a select.</param>
[Experimental("DRDATA001")]
internal sealed record ChainMember(
    string Statement,
    IReadOnlyList<SqlParameter> Parameters,
    IReadOnlyList<(int Parameter, int SourceMember, int SourceColumn)> References,
    IReadOnlyList<string> ReadBackColumns,
    bool IsInsert
);
