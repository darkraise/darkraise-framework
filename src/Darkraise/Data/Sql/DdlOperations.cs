using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Sql;

/// <summary>A schema statement, written by <see cref="SqlDialect.Generate(DdlOperation)"/>.</summary>
[Experimental("DRDATA001")]
internal abstract record DdlOperation;

/// <summary>Creates <see cref="Schema"/> unless it exists.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateSchemaOperation(string Schema) : DdlOperation;

/// <summary>
/// A column of a created table; <see cref="DefaultSql"/> is written verbatim, <see cref="Collation"/> after the type
/// when set.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record DdlColumn(
    string Name,
    string StoreType,
    bool Nullable,
    bool Identity,
    string? DefaultSql,
    string? Collation = null
);

/// <summary>A primary key named <see cref="Name"/> over <see cref="Columns"/>, in order.</summary>
[Experimental("DRDATA001")]
internal sealed record DdlKey(string Name, IReadOnlyList<string> Columns);

/// <summary>Creates <see cref="Table"/> with its columns and, when set, its primary key.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateTableOperation(SqlTable Table, IReadOnlyList<DdlColumn> Columns, DdlKey? PrimaryKey) : DdlOperation;

/// <summary>Creates an index named <see cref="Name"/> on <see cref="Table"/>'s <see cref="Columns"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateIndexOperation(string Name, SqlTable Table, IReadOnlyList<string> Columns, bool Unique)
    : DdlOperation
{
    /// <summary>Those of <see cref="Columns"/> that can be NULL.</summary>
    public IReadOnlyList<string> NullableColumns { get; init; } = [];
}

/// <summary>Drops every table of <see cref="Tables"/> that exists, in one command.</summary>
[Experimental("DRDATA001")]
internal sealed record DropTableOperation(IReadOnlyList<SqlTable> Tables) : DdlOperation
{
    /// <summary>
    /// The foreign keys of <see cref="Tables"/>, for a server that drops no table another one still references.
    /// </summary>
    public IReadOnlyList<SqlForeignKey> ForeignKeys { get; init; } = [];
}

/// <summary>A foreign key constraint of <see cref="Dependent"/>.</summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlForeignKey(SqlTable Dependent, string Name);

/// <summary>Creates the database <see cref="Name"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateDatabaseOperation(string Name) : DdlOperation;

/// <summary>Drops the database <see cref="Name"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record DropDatabaseOperation(string Name) : DdlOperation;

/// <summary>What the database does to the dependent rows when a principal row is deleted.</summary>
[Experimental("DRDATA001")]
internal enum ReferentialAction
{
    /// <summary>No clause: the database refuses the delete at the statement's end while a dependent row refers to it.</summary>
    NoAction,

    /// <summary><c>ON DELETE CASCADE</c>: the dependent rows are deleted too.</summary>
    Cascade,

    /// <summary><c>ON DELETE SET NULL</c>: the dependent rows' foreign-key columns are set to NULL.</summary>
    SetNull,

    /// <summary><c>ON DELETE RESTRICT</c>: the database refuses the delete at once while a dependent row refers to it.</summary>
    Restrict,
}

/// <summary>
/// Adds the foreign key <see cref="Name"/> from <see cref="Dependent"/>'s <see cref="Columns"/> to
/// <see cref="Principal"/>'s <see cref="PrincipalColumns"/>, in order.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record AddForeignKeyOperation(
    SqlTable Dependent,
    string Name,
    IReadOnlyList<string> Columns,
    SqlTable Principal,
    IReadOnlyList<string> PrincipalColumns,
    ReferentialAction OnDelete
) : DdlOperation;
