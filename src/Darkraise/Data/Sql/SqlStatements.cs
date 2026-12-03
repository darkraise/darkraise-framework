using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>A table, schema-qualified when <see cref="Schema"/> is set.</summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlTable(string? Schema, string Name);

/// <summary>A column with the store type the model gives it and the kind its binder writes.</summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlColumn(string Name, string StoreType, ScalarKind Kind);

/// <summary>An insert of <see cref="Written"/>, returning <see cref="Returning"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record InsertStatement(SqlTable Table, IReadOnlyList<SqlColumn> Written, IReadOnlyList<SqlColumn> Returning);

/// <summary>An update of <see cref="Set"/> on the row of <see cref="Key"/>, returning <see cref="Returning"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record UpdateStatement(
    SqlTable Table,
    IReadOnlyList<SqlColumn> Set,
    IReadOnlyList<SqlColumn> Key,
    IReadOnlyList<SqlColumn> Returning
);

/// <summary>A delete of the row of <see cref="Key"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record DeleteStatement(SqlTable Table, IReadOnlyList<SqlColumn> Key);

/// <summary>A select of <see cref="Columns"/> from the row of <see cref="Key"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record SelectByKeyStatement(SqlTable Table, IReadOnlyList<SqlColumn> Columns, IReadOnlyList<SqlColumn> Key);
