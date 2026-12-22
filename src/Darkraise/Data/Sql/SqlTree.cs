using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>A scalar expression of a query's SQL: the kind it reads as, its store type and whether it can be NULL.</summary>
/// <param name="Kind">The kind the expression's value is read and written as; a predicate's is <see cref="ScalarKind.Boolean"/>.</param>
/// <param name="StoreType">The store type the value has in the database; a predicate's is <c>boolean</c>.</param>
/// <param name="MayBeNull">Whether the expression can evaluate to NULL.</param>
[Experimental("DRDATA001")]
internal abstract record SqlExpression(ScalarKind Kind, string StoreType, bool MayBeNull);

/// <summary>A column of the source aliased <see cref="Table"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlColumnRef(string Table, string Name, ScalarKind Kind, string StoreType, bool MayBeNull)
    : SqlExpression(Kind, StoreType, MayBeNull)
{
    /// <summary>The collation the model gives the column read, a derived table's included; null when it names none.</summary>
    public string? Collation { get; init; }
}

/// <summary>Identifies a parameter's value: the shape's value slot, the transform applied to it and the key part read.</summary>
/// <param name="Slot">The value slot; <see cref="ModuleSlot"/> for a value the module supplies itself.</param>
/// <param name="Variant">The transform applied to the slot's value.</param>
/// <param name="Part">The 1-based index of the key part read from an entity value; 0 for any other parameter.</param>
[Experimental("DRDATA001")]
internal readonly record struct ParameterKey(int Slot, int Variant, int Part = 0)
{
    /// <summary>The slot of a parameter whose value the module supplies, not the query.</summary>
    public const int ModuleSlot = -1;
}

/// <summary>A parameter: one placeholder per distinct key and store type.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlParameter(ParameterKey Key, ScalarKind Kind, string StoreType, bool MayBeNull)
    : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary>
/// The only literals a query's text holds (<c>0</c>, <c>1</c>, <c>2</c>, <c>4294967295</c>, <c>''</c>, <c>TRUE</c>,
/// <c>FALSE</c>, <c>NULL</c>); every other value is a parameter.
/// </summary>
[Experimental("DRDATA001")]
internal enum SqlLiteralKind
{
    Zero,
    One,
    Two,

    /// <summary><see cref="uint.MaxValue"/>, where a row-version counter wraps to 0.</summary>
    UInt32Max,
    EmptyString,
    True,
    False,
    Null,
}

/// <summary>
/// A literal; <c>0</c>, <c>1</c> and <c>2</c> are <c>integer</c>, <c>4294967295</c> <c>bigint</c>, the empty string
/// <c>text</c>, NULL <c>text</c> and nullable.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record SqlLiteral(SqlLiteralKind Literal)
    : SqlExpression(KindOf(Literal), StoreTypeOf(Literal), Literal == SqlLiteralKind.Null)
{
    private static ScalarKind KindOf(SqlLiteralKind literal) =>
        literal switch
        {
            SqlLiteralKind.Zero or SqlLiteralKind.One or SqlLiteralKind.Two => ScalarKind.Int32,
            SqlLiteralKind.UInt32Max => ScalarKind.Int64,
            SqlLiteralKind.True or SqlLiteralKind.False => ScalarKind.Boolean,
            _ => ScalarKind.String,
        };

    private static string StoreTypeOf(SqlLiteralKind literal) =>
        KindOf(literal) switch
        {
            ScalarKind.Int32 => "integer",
            ScalarKind.Int64 => "bigint",
            ScalarKind.Boolean => "boolean",
            _ => "text",
        };
}

/// <summary>The binary operators of a query's SQL.</summary>
[Experimental("DRDATA001")]
internal enum SqlOperator
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    And,
    Or,
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,
    Concat,
}

/// <summary>A binary operation.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlBinary(
    SqlOperator Operator,
    SqlExpression Left,
    SqlExpression Right,
    ScalarKind Kind,
    string StoreType,
    bool MayBeNull
) : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary>The unary operators of a query's SQL.</summary>
[Experimental("DRDATA001")]
internal enum SqlUnaryOperator
{
    Not,
    Negate,
    IsNull,
    IsNotNull,
}

/// <summary>A unary operation.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlUnary(
    SqlUnaryOperator Operator,
    SqlExpression Operand,
    ScalarKind Kind,
    string StoreType,
    bool MayBeNull
) : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary>The string methods a query translates.</summary>
[Experimental("DRDATA001")]
internal enum SqlStringOperation
{
    Contains,
    StartsWith,
    EndsWith,
    Length,
    Lower,
    Upper,
    Trim,
}

/// <summary>A string method, written in the dialect's form.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlStringFunction(
    SqlStringOperation Operation,
    IReadOnlyList<SqlExpression> Arguments,
    ScalarKind Kind,
    string StoreType,
    bool MayBeNull
) : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary><c>Match LIKE Pattern</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlLike(SqlExpression Match, SqlExpression Pattern)
    : SqlExpression(ScalarKind.Boolean, "boolean", Match.MayBeNull || Pattern.MayBeNull);

/// <summary><c>Item = ANY(Array)</c>: whether the array parameter holds the item.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlAny(SqlExpression Item, SqlExpression Array)
    : SqlExpression(ScalarKind.Boolean, "boolean", Item.MayBeNull || Array.MayBeNull);

/// <summary>One branch of a <see cref="SqlCase"/>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlWhen(SqlExpression When, SqlExpression Then);

/// <summary><c>CASE WHEN … THEN … ELSE … END</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlCase(
    IReadOnlyList<SqlWhen> Branches,
    SqlExpression Else,
    ScalarKind Kind,
    string StoreType,
    bool MayBeNull
) : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary><c>COALESCE(…)</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlCoalesce(IReadOnlyList<SqlExpression> Arguments, ScalarKind Kind, string StoreType, bool MayBeNull)
    : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary><c>EXISTS (…)</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlExists(SelectExpression Select) : SqlExpression(ScalarKind.Boolean, "boolean", false);

/// <summary>A cast the translator writes: <c>Operand::TargetType</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlCast(SqlExpression Operand, string TargetType, ScalarKind Kind)
    : SqlExpression(Kind, TargetType, Operand.MayBeNull);

/// <summary>The date and time fields <see cref="SqlDatePart"/> extracts.</summary>
[Experimental("DRDATA001")]
internal enum SqlDateField
{
    Year,
    Month,
    Day,
    DayOfYear,
    DayOfWeek,
    Hour,
    Minute,
    Second,
}

/// <summary>A date or time field of <c>Operand</c> as an integer; the second is truncated, as C#'s is.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlDatePart(SqlDateField Field, SqlExpression Operand)
    : SqlExpression(ScalarKind.Int32, "integer", Operand.MayBeNull);

/// <summary>
/// <c>Operand</c> truncated to the day, in its own type; with <c>Utc</c>, a <c>timestamp with time zone</c> truncated at
/// UTC's midnight rather than the session's.
/// </summary>
[Experimental("DRDATA001")]
internal sealed record SqlDateTruncate(SqlExpression Operand, bool Utc)
    : SqlExpression(Operand.Kind, Operand.StoreType, Operand.MayBeNull);

/// <summary>A <c>timestamp with time zone</c> as UTC's wall-clock <c>timestamp</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlAtUtc(SqlExpression Operand)
    : SqlExpression(ScalarKind.DateTime, "timestamp without time zone", Operand.MayBeNull);

/// <summary>The aggregates a query translates.</summary>
[Experimental("DRDATA001")]
internal enum SqlAggregateKind
{
    Count,
    Sum,
    Average,
    Min,
    Max,
}

/// <summary>An aggregate; only <c>COUNT(*)</c> has no operand, and the dialect refuses any other without one.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlAggregate(
    SqlAggregateKind Aggregate,
    SqlExpression? Operand,
    ScalarKind Kind,
    string StoreType,
    bool MayBeNull
) : SqlExpression(Kind, StoreType, MayBeNull)
{
    /// <summary>
    /// The rows the aggregate reads, as <c>CASE WHEN Filter THEN Operand END</c>; a <c>COUNT</c> with no operand counts
    /// the rows the filter keeps. Null for every row.
    /// </summary>
    public SqlExpression? Filter { get; init; }

    /// <summary>Whether the aggregate reads each distinct operand value once; it needs an operand.</summary>
    public bool Distinct { get; init; }
}

/// <summary><c>(SELECT …)</c> as a value: a select of one column and at most one row.</summary>
/// <param name="Select">The select; its one projected column is the value.</param>
/// <param name="Kind">The kind the value is read as.</param>
/// <param name="StoreType">The store type of the projected column.</param>
/// <param name="MayBeNull">Whether the value can be NULL, which it is when the select returns no row.</param>
[Experimental("DRDATA001")]
internal sealed record SqlScalarSubquery(SelectExpression Select, ScalarKind Kind, string StoreType, bool MayBeNull)
    : SqlExpression(Kind, StoreType, MayBeNull);

/// <summary>A select: its source, filter, grouping, order, paging, distinctness and select list.</summary>
[Experimental("DRDATA001")]
internal sealed record SelectExpression(
    SqlSource? Source,
    SqlExpression? Predicate,
    IReadOnlyList<SqlOrdering> Orderings,
    SqlExpression? Limit,
    SqlExpression? Offset,
    bool Distinct,
    IReadOnlyList<SqlProjection> Projection
)
{
    /// <summary>The <c>GROUP BY</c> expressions; empty when the select is not grouped.</summary>
    public IReadOnlyList<SqlExpression> GroupBy { get; init; } = [];

    /// <summary>The <c>HAVING</c> predicate over the groups, or null.</summary>
    public SqlExpression? Having { get; init; }
}

/// <summary>The source a select reads, under its alias.</summary>
[Experimental("DRDATA001")]
internal abstract record SqlSource(string Alias)
{
    /// <summary>
    /// Whether the source aliased <paramref name="alias"/> is read through the right side of a LEFT JOIN of this
    /// source, so that every column read from it may be NULL.
    /// </summary>
    public virtual bool IsNullable(string alias) => false;

    /// <summary>Whether this source is, or joins, the source aliased <paramref name="alias"/>.</summary>
    public virtual bool Declares(string alias) => Alias == alias;
}

/// <summary>A table under an alias.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlTableSource(SqlTable Table, string Alias) : SqlSource(Alias);

/// <summary>A select read as a derived table under an alias.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlDerivedSource(SelectExpression Select, string Alias) : SqlSource(Alias);

/// <summary>
/// A raw SQL text read as a derived table under an alias. Hole <c>i</c> is <see cref="Holes"/>[i], whose store type is
/// empty: its placeholder is written with no cast, so the text decides the type.
/// </summary>
/// <param name="Segments">The text's pieces in order.</param>
/// <param name="Holes">The parameter of each argument, by argument index.</param>
/// <param name="Alias">The alias the select over it reads.</param>
[Experimental("DRDATA001")]
internal sealed record SqlRawSource(IReadOnlyList<RawSegment> Segments, IReadOnlyList<SqlParameter> Holes, string Alias)
    : SqlSource(Alias);

/// <summary>The set operations a query translates.</summary>
[Experimental("DRDATA001")]
internal enum SqlSetKind
{
    Union,
    UnionAll,
    Intersect,
    Except,
}

/// <summary>
/// Two selects combined by a set operation and read as a derived table under an alias. Each operand keeps its own
/// aliases, orderings and paging, and both project the same columns in the same order under the same aliases.
/// </summary>
/// <param name="Left">The left operand.</param>
/// <param name="Right">The right operand.</param>
/// <param name="Kind">The set operation.</param>
/// <param name="Alias">The alias the select over it reads.</param>
[Experimental("DRDATA001")]
internal sealed record SqlSetSource(SelectExpression Left, SelectExpression Right, SqlSetKind Kind, string Alias)
    : SqlSource(Alias);

/// <summary>The kinds of join.</summary>
[Experimental("DRDATA001")]
internal enum SqlJoinKind
{
    Inner,
    Left,
    Cross,

    /// <summary>A derived table that reads the left side's row (SQL Server's <c>CROSS APPLY</c>).</summary>
    CrossApply,
}

/// <summary>
/// <see cref="Left"/> joined with <see cref="Right"/>; the join's alias is its right side's. Every table and derived
/// table of one select's sources keeps its own alias.
/// </summary>
/// <param name="Left">The left side, itself a join when joins are chained.</param>
/// <param name="Right">The right side; a join here is written in parentheses.</param>
/// <param name="Kind">The kind of join.</param>
/// <param name="On">The join condition; null only for <see cref="SqlJoinKind.Cross"/> and <see cref="SqlJoinKind.CrossApply"/>.</param>
[Experimental("DRDATA001")]
internal sealed record SqlJoinSource(SqlSource Left, SqlSource Right, SqlJoinKind Kind, SqlExpression? On)
    : SqlSource(Right.Alias)
{
    /// <inheritdoc/>
    public override bool IsNullable(string alias) =>
        (Kind == SqlJoinKind.Left && Right.Declares(alias)) || Left.IsNullable(alias) || Right.IsNullable(alias);

    /// <inheritdoc/>
    public override bool Declares(string alias) => Left.Declares(alias) || Right.Declares(alias);
}

/// <summary><c>ROW_NUMBER() OVER (PARTITION BY … ORDER BY …)</c>, the one window function.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlRowNumber(IReadOnlyList<SqlExpression> PartitionBy, IReadOnlyList<SqlOrdering> OrderBy)
    : SqlExpression(ScalarKind.Int64, "bigint", false);

/// <summary>One key of an <c>ORDER BY</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlOrdering(SqlExpression Expression, bool Descending);

/// <summary>One item of a select list, aliased when <see cref="Alias"/> is set.</summary>
[Experimental("DRDATA001")]
internal sealed record SqlProjection(SqlExpression Expression, string? Alias);

/// <summary>One assignment of a bulk update's <c>SET</c> list.</summary>
/// <param name="Column">The target's column written, named in the text as the dialect's <c>SetColumn</c> writes it.</param>
/// <param name="Value">The value written, over the target's alias and, in the keyed form, the derived table's.</param>
/// <param name="Property">The property written, as <c>Type.Property</c>, which a refusal of the setter names.</param>
[Experimental("DRDATA001")]
internal sealed record SqlSetter(SqlColumn Column, SqlExpression Value, string Property)
{
    /// <summary>Whether it bumps the row version, which every update does.</summary>
    public bool IsBump { get; init; }
}

/// <summary>One key column of a keyed bulk statement: the target's column and the derived table's column it equals.</summary>
/// <param name="Target">The target's key column.</param>
/// <param name="SourceColumn">The name the derived table gives that key column.</param>
[Experimental("DRDATA001")]
internal sealed record SqlKeyPair(SqlColumn Target, string SourceColumn);

/// <summary>
/// An update of the rows of <see cref="Table"/>, read under <see cref="Alias"/>. It is direct, changing the rows
/// <see cref="Predicate"/> keeps (every row when it is null), or keyed, changing the rows whose key is a row of
/// <see cref="Source"/>; a keyed update has a source, its alias and at least one key pair, and no predicate.
/// </summary>
/// <param name="Table">The table updated.</param>
/// <param name="Alias">The alias the setters, the predicate and the key conditions read the table under.</param>
/// <param name="Setters">The <c>SET</c> list, in text order; never empty.</param>
[Experimental("DRDATA001")]
internal sealed record UpdateExpression(SqlTable Table, string Alias, IReadOnlyList<SqlSetter> Setters)
{
    /// <summary>The direct form's filter over the table, or null.</summary>
    public SqlExpression? Predicate { get; init; }

    /// <summary>The keyed form's select, written as a derived table; null in the direct form.</summary>
    public SelectExpression? Source { get; init; }

    /// <summary>The derived table's alias; null in the direct form.</summary>
    public string? SourceAlias { get; init; }

    /// <summary>The keyed form's key columns; empty in the direct form.</summary>
    public IReadOnlyList<SqlKeyPair> Keys { get; init; } = [];
}

/// <summary>
/// A delete of the rows of <see cref="Table"/>, read under <see cref="Alias"/>: direct or keyed, as an
/// <see cref="UpdateExpression"/> is.
/// </summary>
/// <param name="Table">The table deleted from.</param>
/// <param name="Alias">The alias the predicate and the key conditions read the table under.</param>
[Experimental("DRDATA001")]
internal sealed record DeleteExpression(SqlTable Table, string Alias)
{
    /// <summary>The direct form's filter over the table, or null.</summary>
    public SqlExpression? Predicate { get; init; }

    /// <summary>The keyed form's select, written as a derived table; null in the direct form.</summary>
    public SelectExpression? Source { get; init; }

    /// <summary>The derived table's alias; null in the direct form.</summary>
    public string? SourceAlias { get; init; }

    /// <summary>The keyed form's key columns; empty in the direct form.</summary>
    public IReadOnlyList<SqlKeyPair> Keys { get; init; } = [];
}

/// <summary>A statement's text and its placeholders: placeholder <c>$i+1</c> is <c>Placeholders[i]</c>.</summary>
[Experimental("DRDATA001")]
internal sealed record GeneratedQuery(string Sql, IReadOnlyList<SqlParameter> Placeholders)
{
    /// <summary>
    /// The list placeholders of a dialect that writes a list as one placeholder per element, in text order: the text is a
    /// template until <see cref="SqlDialect.FinishLists"/> writes each list for its length. Empty otherwise.
    /// </summary>
    public IReadOnlyList<SqlListHole> Lists { get; init; } = [];
}

/// <summary>A list <c>Contains</c> in a template text (owner decision 5: a padded <c>IN</c> list).</summary>
/// <param name="Placeholder">The index, among the text's placeholders, of the list's own.</param>
/// <param name="ItemHoles">
/// How many placeholders the compared item holds: those just before <paramref name="Placeholder"/>, dropped with the item
/// when the list is empty.
/// </param>
[Experimental("DRDATA001")]
internal sealed record SqlListHole(int Placeholder, int ItemHoles)
{
    /// <summary>The item's column, or an expression's store type, on a dialect whose placeholders are numbered.</summary>
    public SqlColumn Item { get; init; }

    /// <summary>The kind of the list's values, on a dialect whose placeholders are numbered.</summary>
    public ScalarKind Kind { get; init; }
}

/// <summary>Questions about a SQL tree's nodes.</summary>
[Experimental("DRDATA001")]
internal static class SqlNodes
{
    /// <summary>Whether <paramref name="node"/> is a condition rather than a value of kind boolean.</summary>
    public static bool IsPredicate(SqlExpression node) =>
        node
            is SqlBinary { Kind: ScalarKind.Boolean }
                or SqlUnary { Kind: ScalarKind.Boolean }
                or SqlStringFunction { Kind: ScalarKind.Boolean }
                or SqlLike
                or SqlAny
                or SqlExists;

    /// <summary>Whether <paramref name="node"/> can differ between rows: it reads a column, an aggregate or a subquery.</summary>
    public static bool ReadsRow(SqlExpression node) =>
        Holds(node, static part => part is SqlColumnRef or SqlAggregate or SqlRowNumber or SqlExists or SqlScalarSubquery);

    /// <summary>
    /// Whether <paramref name="node"/> is or holds a subquery, or a list <c>Contains</c>, which a long list turns into one
    /// (<see cref="SqlDialect.PackList"/>).
    /// </summary>
    public static bool HoldsSubquery(SqlExpression node) =>
        Holds(node, static part => part is SqlExists or SqlScalarSubquery or SqlAny);

    /// <summary>Whether <paramref name="test"/> holds for <paramref name="node"/> or a node under it; a subquery is not entered.</summary>
    public static bool Holds(SqlExpression node, Func<SqlExpression, bool> test) =>
        test(node) || Operands(node).Any(operand => Holds(operand, test));

    private static IEnumerable<SqlExpression> Operands(SqlExpression node) =>
        node switch
        {
            SqlBinary binary => [binary.Left, binary.Right],
            SqlUnary unary => [unary.Operand],
            SqlStringFunction function => function.Arguments,
            SqlLike like => [like.Match, like.Pattern],
            SqlAny any => [any.Item, any.Array],
            SqlCase sqlCase => [.. sqlCase.Branches.SelectMany(branch => new[] { branch.When, branch.Then }), sqlCase.Else],
            SqlCoalesce coalesce => coalesce.Arguments,
            SqlCast cast => [cast.Operand],
            SqlDatePart part => [part.Operand],
            SqlDateTruncate truncate => [truncate.Operand],
            SqlAtUtc utc => [utc.Operand],
            SqlAggregate aggregate => [.. new[] { aggregate.Operand, aggregate.Filter }.OfType<SqlExpression>()],
            SqlRowNumber number => [.. number.PartitionBy, .. number.OrderBy.Select(ordering => ordering.Expression)],
            _ => [],
        };
}
