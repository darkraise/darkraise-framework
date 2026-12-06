using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Sql;

/// <summary>A schema statement, written by <see cref="SqlDialect.Generate(DdlOperation)"/>.</summary>
[Experimental("DRDATA001")]
internal abstract record DdlOperation;

/// <summary>Creates <see cref="Schema"/> unless it exists.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateSchemaOperation(string Schema) : DdlOperation;

/// <summary>A column of a created table; <see cref="DefaultSql"/> is written verbatim.</summary>
[Experimental("DRDATA001")]
internal sealed record DdlColumn(string Name, string StoreType, bool Nullable, bool Identity, string? DefaultSql);

/// <summary>A primary key named <see cref="Name"/> over <see cref="Columns"/>, in order.</summary>
[Experimental("DRDATA001")]
internal sealed record DdlKey(string Name, IReadOnlyList<string> Columns);

/// <summary>Creates <see cref="Table"/> with its columns and, when set, its primary key.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateTableOperation(SqlTable Table, IReadOnlyList<DdlColumn> Columns, DdlKey? PrimaryKey) : DdlOperation;

/// <summary>Creates an index named <see cref="Name"/> on <see cref="Table"/>'s <see cref="Columns"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateIndexOperation(string Name, SqlTable Table, IReadOnlyList<string> Columns, bool Unique)
    : DdlOperation;

/// <summary>Drops every table of <see cref="Tables"/> that exists, in one statement.</summary>
[Experimental("DRDATA001")]
internal sealed record DropTableOperation(IReadOnlyList<SqlTable> Tables) : DdlOperation;

/// <summary>Creates the database <see cref="Name"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record CreateDatabaseOperation(string Name) : DdlOperation;

/// <summary>Drops the database <see cref="Name"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record DropDatabaseOperation(string Name) : DdlOperation;
