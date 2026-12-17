using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>Turns statement descriptions into a database's SQL text.</summary>
[Experimental("DRDATA001")]
internal abstract class SqlDialect
{
    /// <summary>The database product's name, as messages write it.</summary>
    public abstract string ProductName { get; }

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

    /// <summary>Whether the driver's getter for <paramref name="kind"/> reads a value of <paramref name="storeType"/> uncast.</summary>
    public abstract bool Reads(ScalarKind kind, string storeType);

    /// <summary>The type the driver writes a parameter of <paramref name="kind"/> as.</summary>
    public abstract string WrittenType(ScalarKind kind);

    /// <summary>Whether <paramref name="storeType"/> is the type the driver writes a parameter of <paramref name="kind"/> as.</summary>
    protected abstract bool IsWrittenType(ScalarKind kind, string storeType);

    /// <summary>The type a select-list value of <paramref name="kind"/> is cast to when the driver cannot read its store type.</summary>
    protected abstract string ReadType(ScalarKind kind);

    /// <summary>
    /// The type a value of <paramref name="storeType"/> is cast through on its way to or from any other type, or null when
    /// it is cast directly.
    /// </summary>
    protected virtual string? CastThrough(string storeType) => null;

    /// <summary>
    /// The type a value of <paramref name="kind"/> stored as <paramref name="storeType"/> is cast to before arithmetic, SUM
    /// and AVG, where the server would compute in the store type; null where the written type's cast is enough.
    /// </summary>
    private protected virtual string? ComputedAs(ScalarKind kind, string storeType) => null;

    /// <summary>
    /// The two values a <c>CASE</c> or a <c>COALESCE</c> chooses between and the store type of its result, given the type
    /// <paramref name="storeType"/> the translation gives it. A later cast trusts that type, so a database that computes in
    /// the store type brings values of two types to one first.
    /// </summary>
    public virtual (SqlExpression First, SqlExpression Second, string StoreType) Branches(
        SqlExpression first,
        SqlExpression second,
        string storeType
    ) => (first, second, storeType);

    /// <summary>
    /// The store type a value takes beside a branch of <paramref name="storeType"/> in a <c>CASE</c> or a <c>COALESCE</c>,
    /// where the branch's own type would refuse or cut a value the result holds; null gives it the branch's own mapping.
    /// </summary>
    public virtual string? ValueBeside(string storeType) => null;

    /// <summary>
    /// The type a selected value the server computed in <paramref name="storeType"/> is cast to, where the driver would read
    /// it with another Kind; null reads it as it is.
    /// </summary>
    private protected virtual string? ReadThrough(string storeType) => null;

    /// <summary>The function that gives a subquery's value, or a literal where it returns no row.</summary>
    private protected virtual string SubqueryDefault => "COALESCE";

    /// <summary>
    /// A string method's text over its arguments' text: one string per entry of
    /// <see cref="StringFunctionOccurrences"/> when it lists any, else one per argument, in order.
    /// </summary>
    protected abstract string StringFunction(SqlStringOperation operation, IReadOnlyList<string> arguments);

    /// <summary>
    /// The argument each operand of <see cref="StringFunction"/>'s text stands for, in the order the text writes them, or
    /// null when the text writes each argument once, in order.
    /// </summary>
    /// <remarks>
    /// A dialect whose placeholders are numbered per occurrence lists every occurrence, so the writer renders, and binds,
    /// one operand per occurrence in text order.
    /// </remarks>
    protected virtual IReadOnlyList<int>? StringFunctionOccurrences(SqlStringOperation operation) => null;

    /// <summary>Whether <see cref="StringFunction"/> writes <paramref name="operation"/> as a comparison.</summary>
    protected abstract bool StringFunctionCompares(SqlStringOperation operation);

    /// <summary>The text of <c>match LIKE pattern</c>.</summary>
    protected abstract string Like(string match, string pattern);

    /// <summary>
    /// The text of whether the array holds the item; on a <see cref="SqlPlaceholderMode.PerOccurrence"/> dialect,
    /// <paramref name="array"/> is the elements' placeholders separated by commas.
    /// </summary>
    protected abstract string Any(string item, string array);

    /// <summary>The text of a cast of <paramref name="operand"/>, already parenthesised as needed, to <paramref name="targetType"/>.</summary>
    protected abstract string Cast(string operand, string targetType);

    /// <summary>The text of <paramref name="field"/> of <paramref name="operand"/>, as an integer.</summary>
    protected abstract string DatePart(SqlDateField field, string operand);

    /// <summary>
    /// The text of <paramref name="operand"/>, of type <paramref name="storeType"/>, truncated to the day, at UTC's midnight
    /// when <paramref name="utc"/>.
    /// </summary>
    protected abstract string DateTruncate(string operand, bool utc, string storeType);

    /// <summary>The text of a <c>timestamp with time zone</c> <paramref name="operand"/> as UTC's wall-clock time.</summary>
    protected abstract string AtUtc(string operand);

    /// <summary>The keyword of a set operation between its two operands.</summary>
    protected abstract string SetOperator(SqlSetKind kind);

    /// <summary>The text of one operand of a set operation, around its select's text.</summary>
    protected abstract string SetOperand(string select);

    /// <summary>The paging clause, with its leading space: empty when neither is set.</summary>
    protected abstract string Paging(string? limit, string? offset);

    /// <summary>
    /// The text of a keyed update: the rows of <paramref name="target"/> whose key is a row of the derived table.
    /// </summary>
    /// <param name="target">The table and its quoted alias, written <c>&lt;table&gt; AS &lt;alias&gt;</c>.</param>
    /// <param name="targetAlias">The target's quoted alias.</param>
    /// <param name="set">The <c>SET</c> list.</param>
    /// <param name="source">The derived table's select.</param>
    /// <param name="alias">The derived table's quoted alias.</param>
    /// <param name="keys">The conditions that equate the target's key with the derived table's.</param>
    protected abstract string KeyedUpdate(
        string target,
        string targetAlias,
        string set,
        string source,
        string alias,
        string keys
    );

    /// <summary>The text of an update of the rows <paramref name="where"/> keeps.</summary>
    /// <param name="target">The table and its quoted alias, written <c>&lt;table&gt; AS &lt;alias&gt;</c>.</param>
    /// <param name="targetAlias">The target's quoted alias.</param>
    /// <param name="set">The <c>SET</c> list.</param>
    /// <param name="where">The <c>WHERE</c> clause with its leading space, or empty.</param>
    private protected virtual string DirectUpdate(string target, string targetAlias, string set, string where) =>
        "UPDATE " + target + " SET " + set + where;

    /// <summary>The text of a delete of the rows <paramref name="where"/> keeps; parameters as for <see cref="DirectUpdate"/>.</summary>
    private protected virtual string DirectDelete(string target, string targetAlias, string where) =>
        "DELETE FROM " + target + where;

    /// <summary>
    /// The text of a keyed delete: the rows of <paramref name="target"/> whose key is a row of the derived table.
    /// </summary>
    /// <param name="target">The table and its quoted alias, written <c>&lt;table&gt; AS &lt;alias&gt;</c>.</param>
    /// <param name="targetAlias">The target's quoted alias.</param>
    /// <param name="source">The derived table's select.</param>
    /// <param name="alias">The derived table's quoted alias.</param>
    /// <param name="keys">The conditions that equate the target's key with the derived table's.</param>
    protected abstract string KeyedDelete(string target, string targetAlias, string source, string alias, string keys);

    /// <summary>Whether <see cref="KeyedUpdate"/> writes the derived table before the <c>SET</c> list.</summary>
    protected virtual bool KeyedSourceBeforeSet => false;

    /// <summary>The column a bulk update's <c>SET</c> item assigns: its quoted name, which PostgreSQL requires.</summary>
    /// <param name="alias">The target's quoted alias.</param>
    /// <param name="column">The column's name.</param>
    /// <param name="keyed">Whether the update is keyed.</param>
    protected virtual string SetColumn(string alias, string column, bool keyed) => Quote(column);

    /// <summary>How placeholders are numbered: one per distinct parameter, or one per occurrence.</summary>
    public abstract SqlPlaceholderMode PlaceholderMode { get; }

    /// <summary>
    /// Whether a predicate is not a value and a boolean value not a condition (SQL Server), so that each is turned into the
    /// other where the text needs it.
    /// </summary>
    private protected virtual bool SeparatesPredicates => false;

    /// <summary>The text of a boolean value that is true or false, outside a condition.</summary>
    private protected virtual string BooleanValue(bool value) => value ? "TRUE" : "FALSE";

    /// <summary>The text of a condition that always or never holds.</summary>
    private protected virtual string ConstantCondition(bool value) => BooleanValue(value);

    /// <summary>The value of <paramref name="condition"/>, NULL when it is unknown and <paramref name="mayBeNull"/> is set.</summary>
    /// <remarks>Used only where <see cref="SeparatesPredicates"/> is true; the result is written as a call is.</remarks>
    private protected virtual string PredicateValue(string condition, bool mayBeNull) => condition;

    /// <summary>Whether <see cref="ParameterEquality"/> writes any text of its own.</summary>
    private protected virtual bool WritesParameterEquality => false;

    /// <summary>
    /// The text that compares <paramref name="column"/>, written as <paramref name="text"/>, with one parameter for
    /// equality when the plain comparison would miss a row or an index; null to write the plain comparison.
    /// </summary>
    /// <param name="column">The column, or the store type of an expression with no name.</param>
    /// <param name="text">The column's text, already parenthesised as a comparison's operand.</param>
    /// <param name="placeholder">The parameter's text.</param>
    /// <param name="equality">The comparison written.</param>
    private protected virtual SqlText? ParameterEquality(
        SqlColumn column,
        string text,
        string placeholder,
        SqlEquality equality
    ) => null;

    /// <summary>
    /// Whether the rows of a select are limited at its head (<c>TOP</c>) and paged only behind an <c>ORDER BY</c>, and an
    /// <c>ORDER BY</c> is refused in an unpaged derived table, over a key with no column and over a repeated key (SQL
    /// Server). <see cref="Paging"/> then writes the clause of a select with an offset.
    /// </summary>
    private protected virtual bool PagesWithTop => false;

    /// <summary>The key of an <c>ORDER BY</c> that orders nothing, where one must be written.</summary>
    private protected virtual string NoOrdering => "(SELECT 1)";

    /// <summary>Whether each column of a derived table needs a name of its own.</summary>
    private protected virtual bool NamesDerivedColumns => MergesDerivedTables;

    /// <summary>
    /// Whether a <c>GROUP BY</c> refuses a key with a subquery or with no column of its own select, and an aggregate an
    /// argument with a subquery (SQL Server): the translator computes them in a derived table and a <c>CROSS APPLY</c>.
    /// </summary>
    public virtual bool GroupsPlainColumnsOnly => false;

    /// <summary>Whether <c>=</c> over two texts ignores trailing spaces, so a blank text equals the empty one.</summary>
    public virtual bool EqualityIgnoresTrailingSpaces => false;

    /// <summary>The wildcards of <see cref="Like"/>, which a pattern built from a value escapes with a backslash.</summary>
    public virtual string LikeWildcards => "%_";

    /// <summary>The function that counts rows as a 64-bit integer.</summary>
    private protected virtual string CountFunction => "COUNT";

    /// <summary>
    /// Whether nested concatenations reach <see cref="Concat"/> as one list of operands, not as the pairs C# writes.
    /// </summary>
    private protected virtual bool FlattensConcat => false;

    /// <summary>
    /// The text of a cast of an operand of kind <paramref name="from"/> to <paramref name="targetType"/>; by default
    /// <see cref="Cast"/>'s, whatever the kind.
    /// </summary>
    private protected virtual string CastFrom(ScalarKind from, string operand, string targetType) => Cast(operand, targetType);

    /// <summary>
    /// Whether <see cref="CastFrom"/> changes an operand of kind <paramref name="from"/>; false leaves the operand as it is
    /// (SQL Server gives a computed decimal a precision of its own, which no cast names).
    /// </summary>
    private protected virtual bool NeedsCast(ScalarKind from, string targetType) => true;

    /// <summary>
    /// The select that returns the rows the statement before it wrote, sent behind each save and bulk statement in the
    /// same command, for a server whose own counts a trigger can change (SQL Server); null where the server's answer is
    /// read (<see cref="RowReader.RecordsAffected"/>).
    /// </summary>
    public virtual string? RowCountStatement => null;

    /// <summary>The most placeholders a statement takes.</summary>
    public virtual int MaxPlaceholders => ushort.MaxValue;

    /// <summary>
    /// Whether a list <c>Contains</c> is written as one placeholder per element rather than as one array parameter.
    /// </summary>
    private protected virtual bool ExpandsLists => PlaceholderMode == SqlPlaceholderMode.PerOccurrence;

    /// <summary>
    /// On a <see cref="SqlPlaceholderMode.Numbered"/> dialect that <see cref="ExpandsLists"/>, the text of whether one of
    /// <paramref name="placeholders"/>, never empty, equals the item, parenthesised unless it binds as <c>IN</c> does.
    /// </summary>
    /// <param name="column">The item's column, or the store type of an expression with no name.</param>
    /// <param name="item">The item's text, already parenthesised as a comparison's operand.</param>
    /// <param name="placeholders">One placeholder per element.</param>
    private protected virtual string AnyOf(SqlColumn column, string item, IReadOnlyList<string> placeholders) =>
        Any(item, string.Join(", ", placeholders));

    /// <summary>
    /// A new list that sends all its values as one parameter, for a statement whose lists need more placeholders than it
    /// takes; null where the database has no such form, and the statement is refused.
    /// </summary>
    public virtual PackedList? PackList() => null;

    /// <summary>
    /// As <see cref="AnyOf"/>, over the one parameter a <see cref="PackList"/> list is sent as.
    /// </summary>
    /// <param name="column">The item's column, or the store type of an expression with no name.</param>
    /// <param name="item">The item's text, already parenthesised as a comparison's operand.</param>
    /// <param name="placeholder">The list's placeholder.</param>
    /// <param name="kind">The kind of the list's values.</param>
    /// <param name="groups">The list's <see cref="PackedList.Groups"/>.</param>
    private protected virtual string AnyOfPacked(
        SqlColumn column,
        string item,
        string placeholder,
        ScalarKind kind,
        int groups
    ) => throw new NotSupportedException("This database reads no list from one parameter.");

    // Private-use characters that mark a list in a template; GeneratedText refuses a text in which they occur elsewhere.
    private const char ListOpen = '\uE000';
    private const char ListClose = '\uE001';

    // On a numbered dialect, between a list's index and its item: the text of a value may be written more than once.
    private const char ListIndexEnd = '\uE002';

    /// <summary>
    /// The text of a template whose <see cref="GeneratedQuery.Lists"/> is not empty, each list written for its length: an
    /// empty list as a condition that never holds, without its item, any other as one placeholder per element.
    /// </summary>
    /// <param name="sql">The template's text.</param>
    /// <param name="lists">The template's lists.</param>
    /// <param name="lengths">
    /// Each list's length, in the order of <paramref name="lists"/>; for a list packed in one parameter its
    /// <see cref="PackedList.Groups"/>, negated.
    /// </param>
    /// <returns>The text to send.</returns>
    public string FinishLists(string sql, IReadOnlyList<SqlListHole> lists, ReadOnlySpan<int> lengths)
    {
        if (PlaceholderMode == SqlPlaceholderMode.PerOccurrence)
            return FinishOccurrences(sql, lengths);
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(lists);
        // The lists' parameters follow every other one, so each list starts where the lists before it end; a list read
        // twice is one parameter list.
        SortedDictionary<int, int> elements = [];
        for (int i = 0; i < lists.Count; i++)
            elements[lists[i].Placeholder] = lengths[i];
        Dictionary<int, int> first = [];
        int next = elements.Count == 0 ? 0 : elements.Keys.First();
        foreach ((int placeholder, int length) in elements)
        {
            first[placeholder] = next;
            next += length < 0 ? 1 : length;
        }

        var text = new StringBuilder(sql.Length);
        int at = 0;
        while (sql.IndexOf(ListOpen, at) is >= 0 and int open)
        {
            int indexEnd = sql.IndexOf(ListIndexEnd, open);
            int close = sql.IndexOf(ListClose, indexEnd);
            int list = int.Parse(sql.AsSpan(open + 1, indexEnd - open - 1), CultureInfo.InvariantCulture);
            SqlListHole hole = lists[list];
            int length = lengths[list];
            text.Append(sql, at, open - at);
            at = close + 1;
            if (length == 0)
            {
                text.Append(ConstantCondition(false));
                continue;
            }
            string item = sql[(indexEnd + 1)..close];
            if (length < 0)
            {
                string packed = Placeholder(first[hole.Placeholder] + 1);
                text.Append(AnyOfPacked(hole.Item, item, packed, hole.Kind, -length));
                continue;
            }
            var placeholders = new string[length];
            for (int i = 0; i < length; i++)
                placeholders[i] = Placeholder(first[hole.Placeholder] + i + 1);
            text.Append(AnyOf(hole.Item, item, placeholders));
        }
        return text.Append(sql, at, sql.Length - at).ToString();
    }

    // FinishLists where each placeholder binds alone: the marks stand in the order of the lists.
    private string FinishOccurrences(string sql, ReadOnlySpan<int> lengths)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var text = new StringBuilder(sql.Length + (lengths.Length * 8));
        string placeholder = Placeholder(1);
        int list = 0;
        int start = -1;
        foreach (char c in sql)
        {
            if (c == ListOpen)
            {
                start = text.Length;
            }
            else if (c == ListClose)
            {
                int length = lengths[list++];
                string item = text.ToString(start, text.Length - start);
                text.Length = start;
                if (length == 0)
                {
                    text.Append(ConstantCondition(false));
                }
                else
                {
                    var array = new StringBuilder(length * 3);
                    for (int i = 0; i < length; i++)
                        array.Append(i == 0 ? "" : ", ").Append(placeholder);
                    text.Append(Any(item, array.ToString()));
                }
            }
            else
            {
                text.Append(c);
            }
        }
        return text.ToString();
    }

    private static GeneratedQuery GeneratedText(string sql, SelectWriter writer)
    {
        int lists = writer.Lists.Count;
        if (
            lists > 0
            && (
                writer.MarksLists
                    ? !Marked(sql)
                    : sql.Count(c => c == ListOpen) != lists || sql.Count(c => c == ListClose) != lists
            )
        )
            throw new NotSupportedException(
                "A list Contains cannot be translated in a query whose text holds the character U+E000, U+E001 or U+E002."
            );
        return new GeneratedQuery(sql, writer.NumberLists()) { Lists = writer.Lists };
    }

    // Whether the marks alternate as the writer writes them: lists do not nest.
    private static bool Marked(string sql)
    {
        char expected = ListOpen;
        foreach (char c in sql)
        {
            if (c is not (ListOpen or ListIndexEnd or ListClose))
                continue;
            if (c != expected)
                return false;
            expected =
                c == ListOpen ? ListIndexEnd
                : c == ListIndexEnd ? ListClose
                : ListOpen;
        }
        return expected == ListOpen;
    }

    /// <summary>The text of a comparison that holds when both sides are equal or both are NULL.</summary>
    public abstract string NullSafeEquals(string left, string right);

    /// <summary>The text of the string concatenation of <paramref name="operands"/>, each already parenthesised as needed.</summary>
    public abstract string Concat(IReadOnlyList<string> operands);

    /// <summary>
    /// The suffix written after an ordering key, with its leading space, that puts NULL first ascending and last
    /// descending as C# does; empty when the key cannot be NULL or the database already orders so.
    /// </summary>
    public abstract string NullOrdering(bool descending, bool nullable);

    /// <summary>The text of a division; <paramref name="integer"/> when both operands are of an integer kind.</summary>
    public abstract string Divide(string left, string right, bool integer);

    /// <summary>How tightly <paramref name="kind"/> binds: a higher value binds more tightly.</summary>
    public abstract int Precedence(SqlOperatorKind kind);

    /// <summary>Whether an operand of the same precedence as <paramref name="kind"/> is parenthesised on either side.</summary>
    public abstract bool NonAssociative(SqlOperatorKind kind);

    /// <summary>Whether an insert or update reads written values back in the same statement.</summary>
    public abstract bool SupportsReturning { get; }

    /// <summary>The clause, without a leading space, that makes a created column an identity column.</summary>
    public abstract string IdentityClause { get; }

    /// <summary>The text after an insert's table name when no column is written.</summary>
    public abstract string EmptyInsertValues { get; }

    /// <summary>The default clause, without a leading space, of a created column of <paramref name="storeType"/>.</summary>
    public abstract string ColumnDefault(string storeType, string sql);

    /// <summary>The clause, without a leading space, that gives a column the collation <paramref name="collation"/>.</summary>
    public abstract string Collate(string collation);

    /// <summary>The setters of a bulk update in the order the statement writes them.</summary>
    /// <exception cref="NotSupportedException">The database cannot run the setters in any order that keeps C#'s meaning.</exception>
    public abstract IReadOnlyList<SqlSetter> OrderSetters(UpdateExpression update, bool keyed);

    /// <summary>
    /// Whether a query's <c>a == b</c> over two nullable operands is written as <see cref="NullSafeEquals"/> rather than
    /// <c>a = b OR (a IS NULL AND b IS NULL)</c>.
    /// </summary>
    public virtual bool NullSafeEqualityInQueries => false;

    /// <summary>The value of the parameter <c>Trim()</c> passes with the characters C#'s <c>Trim()</c> removes.</summary>
    public virtual string TrimArgument(string characters) => characters;

    /// <summary>Why a value of <paramref name="storeType"/> cannot be compared, grouped or made distinct, or null.</summary>
    public virtual string? EqualityProblem(string storeType) => null;

    /// <summary>Whether an outermost select item computed by arithmetic in <paramref name="kind"/> is cast for reading.</summary>
    private protected virtual bool RecastsComputed(ScalarKind kind) => false;

    /// <summary>Whether <see cref="Cast"/> writes a call, whose operand needs no parentheses.</summary>
    private protected virtual bool CastIsCall => false;

    /// <summary>
    /// Whether the database merges a derived table into its outer query, so a grouped outer query names a derived table's
    /// computed key only inside an aggregate, and refuses a derived table that repeats a column name.
    /// </summary>
    private protected virtual bool MergesDerivedTables => false;

    /// <summary>The text of a select and its placeholders, numbered by first appearance.</summary>
    /// <remarks>Two parameter nodes share a placeholder exactly when their key and store type are equal.</remarks>
    public GeneratedQuery Generate(SelectExpression select)
    {
        ArgumentNullException.ThrowIfNull(select);
        var writer = new SelectWriter(this);
        string sql = writer.Select(select, SelectPlace.Outermost);
        return GeneratedText(sql, writer);
    }

    /// <summary>
    /// The text of a bulk update and its placeholders, numbered by first appearance across the whole statement; a
    /// <c>SET</c> target is the column's name alone.
    /// </summary>
    /// <param name="update">The update.</param>
    /// <returns>The text and its placeholders.</returns>
    public GeneratedQuery Generate(UpdateExpression update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var writer = new SelectWriter(this);
        return GeneratedText(Counted(writer.Update(update)), writer);
    }

    /// <summary>The text of a bulk delete and its placeholders, numbered by first appearance.</summary>
    /// <param name="delete">The delete.</param>
    /// <returns>The text and its placeholders.</returns>
    public GeneratedQuery Generate(DeleteExpression delete)
    {
        ArgumentNullException.ThrowIfNull(delete);
        var writer = new SelectWriter(this);
        return GeneratedText(Counted(writer.Delete(delete)), writer);
    }

    /// <summary>
    /// The text of a raw SQL source alone, as sent when no operator is composed on it: its pieces, each hole a bare
    /// placeholder numbered by first appearance.
    /// </summary>
    /// <param name="source">The raw source.</param>
    /// <returns>The text and its placeholders.</returns>
    public GeneratedQuery GenerateRaw(SqlRawSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var writer = new SelectWriter(this);
        string sql = writer.Raw(source);
        return GeneratedText(sql, writer);
    }

    /// <summary>The text of an insert: <c>DEFAULT VALUES</c> when no column is written.</summary>
    public string Generate(InsertStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        string identity = statement.WrittenIdentity is { } column ? ExplicitIdentity(statement.Table, column) : "";
        if (ReadsPastTriggers(statement.HasTriggers, statement.Returning.Count))
            return identity + InsertPastTriggers(statement);
        var text = new StringBuilder(identity).Append(InsertText(statement, Output(statement.Returning)));
        return Finished(text, statement.Returning);
    }

    /// <summary>
    /// The text that lets the insert it precedes write <paramref name="column"/> of <paramref name="table"/>, which the
    /// model takes for an identity; empty where the server takes such an insert as it is.
    /// </summary>
    private protected virtual string ExplicitIdentity(SqlTable table, string column) => "";

    /// <summary>
    /// Whether a save's statement on a table the model declares triggers for reads its <paramref name="returned"/> values
    /// back with a second statement of the same text, after the triggers ran. The second may fail once the first has
    /// written, so such a text runs in a transaction.
    /// </summary>
    public virtual bool ReadsPastTriggers(bool hasTriggers, int returned) => false;

    /// <summary>The text of an insert that <see cref="ReadsPastTriggers"/>.</summary>
    private protected virtual string InsertPastTriggers(InsertStatement statement) =>
        throw new NotSupportedException($"{ProductName} reads an insert's values back in the insert itself.");

    /// <summary>The text of an update as <see cref="InsertPastTriggers"/> writes an insert's.</summary>
    private protected virtual string UpdatePastTriggers(UpdateStatement statement) =>
        throw new NotSupportedException($"{ProductName} reads an update's values back in the update itself.");

    /// <summary>What a save the server refused with error <paramref name="number"/> lacks in its model; null when nothing.</summary>
    public virtual string? RefusedSaveHint(int number) => null;

    /// <summary>
    /// The insert's text up to its values, <paramref name="output"/> (with its leading space, or empty) written before them.
    /// </summary>
    private protected string InsertText(InsertStatement statement, string output)
    {
        var text = new StringBuilder("INSERT INTO ").Append(Table(statement.Table));
        if (statement.Written.Count == 0)
        {
            text.Append(output).Append(' ').Append(EmptyInsertValues);
        }
        else
        {
            text.Append(" (");
            for (int i = 0; i < statement.Written.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Quote(statement.Written[i].Name));
            text.Append(')');
            text.Append(output).Append(" VALUES (");
            for (int i = 0; i < statement.Written.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Parameter(statement.Written[i], i + 1));
            text.Append(')');
        }

        return text.ToString();
    }

    /// <summary>The text of an update; the set columns' parameters come first, then the key's, then the tokens'.</summary>
    public string Generate(UpdateStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        if (ReadsPastTriggers(statement.HasTriggers, statement.Returning.Count))
            return UpdatePastTriggers(statement);
        return Finished(new StringBuilder(UpdateText(statement)), statement.Returning);
    }

    /// <summary>The update's text without a <c>RETURNING</c> clause.</summary>
    private protected string UpdateText(UpdateStatement statement)
    {
        var text = new StringBuilder("UPDATE ").Append(Table(statement.Table)).Append(" SET ");
        for (int i = 0; i < statement.Set.Count; i++)
        {
            text.Append(i == 0 ? "" : ", ")
                .Append(Quote(statement.Set[i].Name))
                .Append(" = ")
                .Append(Parameter(statement.Set[i], i + 1));
        }

        text.Append(Output(statement.Returning));
        AppendWhere(text, statement.Key, statement.Set.Count);
        return AppendTokens(text, statement.Tokens, statement.Set.Count + statement.Key.Count).ToString();
    }

    /// <summary>The text of a delete; the key's parameters come first, then the tokens'.</summary>
    public string Generate(DeleteStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("DELETE FROM ").Append(Table(statement.Table));
        AppendWhere(text, statement.Key, 0);
        AppendTokens(text, statement.Tokens, statement.Key.Count);
        return Finished(text, []);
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

    /// <summary>The text of the select that reads a written row's values back after its statement.</summary>
    /// <exception cref="ArgumentException">The statement reads by the inserted key of a key that is not one column.</exception>
    public string Generate(ReadBackStatement statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var text = new StringBuilder("SELECT ");
        for (int i = 0; i < statement.Columns.Count; i++)
            text.Append(i == 0 ? "" : ", ").Append(SelectColumn(statement.Columns[i]));
        text.Append(" FROM ").Append(Table(statement.Table));
        if (!statement.InsertedKey)
            return AppendWhere(text, statement.Key, 0).ToString();
        if (statement.Key.Count != 1)
            throw new ArgumentException("Only a key of one column is generated by an insert.", nameof(statement));
        return text.Append(" WHERE ").Append(Quote(statement.Key[0].Name)).Append(" = ").Append(LastInsertedKey).ToString();
    }

    /// <summary>
    /// The value of the key the session's last insert generated, read by a later statement of the same session.
    /// </summary>
    /// <exception cref="NotSupportedException">The database reads generated values back in the writing statement.</exception>
    public virtual string LastInsertedKey =>
        throw new NotSupportedException("This database reads generated values back in the writing statement.");

    /// <summary>Whether a transaction takes savepoints.</summary>
    public virtual bool SupportsSavepoints => false;

    /// <summary>
    /// Whether a savepoint deletes an older savepoint of its name (MySQL) instead of shadowing it until it is released
    /// (PostgreSQL).
    /// </summary>
    public virtual bool SavepointReplacesItsName => false;

    /// <summary>
    /// Whether a raw SQL hole may hold an array, sent as one array parameter (PostgreSQL's <c>= ANY({0})</c>); false where
    /// the server has no array parameter (MySQL), which refuses such a hole before any I/O.
    /// </summary>
    public virtual bool SupportsArrayParameters => true;

    /// <summary>
    /// Whether the server folds an unquoted alias to lower case (PostgreSQL), which a raw text's missing column is then
    /// most likely to be; false where an alias keeps its case (MySQL).
    /// </summary>
    public virtual bool FoldsUnquotedAliases => true;

    /// <summary>
    /// The statement that takes a savepoint. <paramref name="identifier"/> is text already fit for SQL: a name the module
    /// wrote itself, or a user's name through <see cref="Quote"/>.
    /// </summary>
    public abstract string CreateSavepoint(string identifier);

    /// <summary>The statement that rolls back to a savepoint; <paramref name="identifier"/> as <see cref="CreateSavepoint"/> takes it.</summary>
    public abstract string RollbackToSavepoint(string identifier);

    /// <summary>The statement that releases a savepoint; <paramref name="identifier"/> as <see cref="CreateSavepoint"/> takes it.</summary>
    /// <remarks>Used only where <see cref="ReleasesSavepoints"/> is true.</remarks>
    public abstract string ReleaseSavepoint(string identifier);

    /// <summary>Whether the server releases savepoints; where it cannot (SQL Server), a release sends nothing.</summary>
    public virtual bool ReleasesSavepoints => true;

    /// <summary>
    /// Whether each user savepoint gets a server name of its own instead of the user's, so that a name the server would
    /// refuse or shadow still works.
    /// </summary>
    public virtual bool NumbersUserSavepoints => false;

    /// <summary>
    /// Whether a user's script may follow a savepoint in one command; false where some statements must come first in theirs.
    /// </summary>
    public virtual bool SavepointLeadsScript => true;

    /// <summary>
    /// Whether <c>ExecuteSqlAsync</c> runs a text with parameters in a transaction of the driver's when none is open: such a
    /// text may hold several statements, each committing alone, so a failure leaves nothing and a retry applies nothing
    /// twice.
    /// </summary>
    public virtual bool RawTextRunsInDriverTransaction => false;

    /// <summary>
    /// Whether <paramref name="sql"/>, a raw text sent with nothing composed and no transaction open, may commit a part that
    /// neither its answer nor its error tells. A failure of it then has an unknown outcome and is not retried.
    /// </summary>
    public virtual bool RawTextMayCommitInParts(string sql) => false;

    /// <summary>Whether a save's inserts and foreign-key updates connected by read-back values may run as one statement.</summary>
    public virtual bool SupportsChainedSaves => false;

    /// <summary>
    /// The text of one chained statement over <paramref name="members"/> (spec §3.5): a member's referenced parameters read
    /// the earlier member's read-back value, and the statement's one result row holds, for each member in order, its
    /// row count, then its read-back values. Placeholders are numbered in member order.
    /// </summary>
    /// <exception cref="NotSupportedException">The dialect does not chain saves.</exception>
    public virtual GeneratedQuery GenerateChain(IReadOnlyList<ChainMember> members) =>
        throw new NotSupportedException("This database does not run chained saves.");

    /// <summary>The text of a schema statement: every identifier quoted, a column's default SQL verbatim.</summary>
    public string Generate(DdlOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation switch
        {
            CreateSchemaOperation schema => CreateSchema(schema.Schema),
            CreateTableOperation table => CreateTable(table),
            CreateIndexOperation index => (index.Unique ? "CREATE UNIQUE INDEX " : "CREATE INDEX ")
                + Quote(index.Name)
                + " ON "
                + Table(index.Table)
                + " ("
                + QuotedList(index.Columns)
                + ")"
                + IndexFilter(index),
            AddForeignKeyOperation key => "ALTER TABLE "
                + Table(key.Dependent)
                + " ADD CONSTRAINT "
                + Quote(key.Name)
                + " FOREIGN KEY ("
                + QuotedList(key.Columns)
                + ") REFERENCES "
                + Table(key.Principal)
                + " ("
                + QuotedList(key.PrincipalColumns)
                + ")"
                + OnDelete(key.OnDelete),
            DropTableOperation drop => DropTables(drop),
            CreateDatabaseOperation database => CreateDatabase(database.Name),
            DropDatabaseOperation database => "DROP DATABASE " + Quote(database.Name),
            _ => throw new UnreachableException(operation.GetType().Name),
        };
    }

    /// <summary>The text that creates the database, run alone and outside a transaction.</summary>
    private protected virtual string CreateDatabase(string database) => "CREATE DATABASE " + Quote(database);

    /// <summary>The statement that creates <paramref name="schema"/> unless it exists.</summary>
    private protected virtual string CreateSchema(string schema) => "CREATE SCHEMA IF NOT EXISTS " + Quote(schema);

    /// <summary>The clause, with its leading space, that keeps rows out of an index; empty when it holds every row.</summary>
    private protected virtual string IndexFilter(CreateIndexOperation index) => "";

    /// <summary>The <c>ON DELETE</c> clause of a foreign key, with its leading space; empty for the server's default.</summary>
    private protected virtual string OnDelete(ReferentialAction action) =>
        action switch
        {
            ReferentialAction.Cascade => " ON DELETE CASCADE",
            ReferentialAction.SetNull => " ON DELETE SET NULL",
            ReferentialAction.Restrict => " ON DELETE RESTRICT",
            _ => "",
        };

    /// <summary>The text that drops the tables of <paramref name="operation"/> that exist.</summary>
    private protected virtual string DropTables(DropTableOperation operation) =>
        "DROP TABLE IF EXISTS " + string.Join(", ", operation.Tables.Select(Table));

    private string CreateTable(CreateTableOperation operation)
    {
        var text = new StringBuilder("CREATE TABLE ").Append(Table(operation.Table)).Append(" (");
        for (int i = 0; i < operation.Columns.Count; i++)
        {
            DdlColumn column = operation.Columns[i];
            text.Append(i == 0 ? "" : ", ").Append(Quote(column.Name)).Append(' ').Append(column.StoreType);
            if (column.Collation is { } collation)
                text.Append(' ').Append(Collate(collation));
            if (!column.Nullable)
                text.Append(" NOT NULL");
            if (column.Identity)
                text.Append(' ').Append(IdentityClause);
            if (column.DefaultSql is { } defaultSql)
                text.Append(' ').Append(ColumnDefault(column.StoreType, defaultSql));
        }

        if (operation.PrimaryKey is { } key)
        {
            text.Append(operation.Columns.Count == 0 ? "" : ", ")
                .Append("CONSTRAINT ")
                .Append(Quote(key.Name))
                .Append(" PRIMARY KEY (")
                .Append(QuotedList(key.Columns))
                .Append(')');
        }

        return text.Append(')').ToString();
    }

    private string QuotedList(IReadOnlyList<string> identifiers) => string.Join(", ", identifiers.Select(Quote));

    private string Parameter(SqlColumn column, int ordinal) => Placeholder(ordinal) + ParameterCast(column);

    private StringBuilder AppendWhere(StringBuilder text, IReadOnlyList<SqlColumn> key, int parametersBefore)
    {
        text.Append(" WHERE ");
        for (int i = 0; i < key.Count; i++)
        {
            text.Append(i == 0 ? "" : " AND ")
                .Append(EqualsParameter(key[i], Parameter(key[i], parametersBefore + i + 1), nullSafe: false));
        }

        return text;
    }

    private StringBuilder AppendTokens(StringBuilder text, IReadOnlyList<SqlTokenColumn> tokens, int parametersBefore)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            string parameter = Parameter(tokens[i].Column, parametersBefore + i + 1);
            text.Append(" AND ").Append(EqualsParameter(tokens[i].Column, parameter, tokens[i].Nullable));
        }

        return text;
    }

    // One of a WHERE's conditions joined by AND, so it is parenthesised only when it binds less tightly than AND.
    private string EqualsParameter(SqlColumn column, string parameter, bool nullSafe)
    {
        string name = Quote(column.Name);
        SqlEquality equality = nullSafe ? SqlEquality.NullSafe : SqlEquality.Equal;
        if (WritesParameterEquality && ParameterEquality(column, name, parameter, equality) is { } special)
            return Precedence(special.Precedence) < Precedence(SqlOperatorKind.And) ? "(" + special.Text + ")" : special.Text;
        return nullSafe ? NullSafeEquals(name, parameter) : name + " = " + parameter;
    }

    private string Counted(string statement) => RowCountStatement is { } count ? statement + "; " + count : statement;

    // A statement that returns rows is counted by them.
    private string Finished(StringBuilder text, IReadOnlyList<SqlColumn> returning)
    {
        if (!ReturnsBeforeRows)
            AppendReturning(text, returning);
        string statement = text.ToString();
        return returning.Count == 0 ? Counted(statement) : statement;
    }

    /// <summary>
    /// Whether a statement names the values it reads back before its <c>VALUES</c> or <c>WHERE</c> (SQL Server's
    /// <c>OUTPUT</c>) rather than at its end (<c>RETURNING</c>).
    /// </summary>
    private protected virtual bool ReturnsBeforeRows => false;

    /// <summary>The written row's value of <paramref name="column"/> as <c>OUTPUT</c> names it.</summary>
    private protected virtual string OutputColumn(SqlColumn column) => SelectColumn(column);

    private string Output(IReadOnlyList<SqlColumn> returning) =>
        ReturnsBeforeRows && returning.Count > 0 ? " OUTPUT " + string.Join(", ", returning.Select(OutputColumn)) : "";

    private StringBuilder AppendReturning(StringBuilder text, IReadOnlyList<SqlColumn> returning)
    {
        if (returning.Count > 0 && !SupportsReturning)
            throw new InvalidOperationException("This database reads no written values back in the writing statement.");
        for (int i = 0; i < returning.Count; i++)
            text.Append(i == 0 ? " RETURNING " : ", ").Append(SelectColumn(returning[i]));
        return text;
    }

    private sealed class SelectWriter(SqlDialect dialect)
    {
        private readonly Dictionary<(ParameterKey Key, string StoreType), int> numbers = [];

        public List<SqlParameter> Placeholders { get; } = [];

        public List<SqlListHole> Lists { get; } = [];

        // On a numbered dialect that expands lists, a list's parameter is numbered behind every other one, since its
        // elements take as many placeholders as it has; until the text is whole its hole counts it from 0.
        private readonly List<SqlParameter> listParameters = [];

        /// <summary>Whether a list's mark holds its index.</summary>
        public bool MarksLists => listParameters.Count > 0;

        /// <summary>Numbers the lists' parameters behind the others, once the text is whole; returns every parameter.</summary>
        public List<SqlParameter> NumberLists()
        {
            if (listParameters.Count == 0)
                return Placeholders;
            for (int i = 0; i < Lists.Count; i++)
                Lists[i] = Lists[i] with { Placeholder = Placeholders.Count + Lists[i].Placeholder };
            return [.. Placeholders, .. listParameters];
        }

        // Only the outermost select list is cast for reading: a derived table's columns are read by the select over it.
        public string Select(SelectExpression select, SelectPlace place)
        {
            bool outermost = place == SelectPlace.Outermost;
            if (dialect.PagesWithTop)
                select = Orderable(select, outermost);
            var text = new StringBuilder("SELECT ");
            if (select.Distinct)
                text.Append("DISTINCT ");
            bool top = dialect.PagesWithTop && select.Limit is not null && select.Offset is null;
            if (top)
                text.Append("TOP(").Append(Operand(select.Limit!, SqlOperatorKind.None)).Append(") ");
            HashSet<string>? names = !outermost && dialect.NamesDerivedColumns ? new(StringComparer.OrdinalIgnoreCase) : null;
            for (int i = 0; i < select.Projection.Count; i++)
            {
                SqlProjection item = select.Projection[i];
                SqlExpression expression = outermost ? ReadCast(item.Expression) : item.Expression;
                string? alias = item.Alias;
                if (alias is null && item.Expression is SqlColumnRef column && !ReferenceEquals(expression, column))
                    alias = column.Name;
                if (alias is null && place == SelectPlace.Derived && names is not null && item.Expression is not SqlColumnRef)
                    alias = "e" + i.ToString(CultureInfo.InvariantCulture);
                // No outer query can name a column a derived table repeats, so a repeat takes a fresh name.
                if (names is not null && (alias ?? (item.Expression as SqlColumnRef)?.Name) is { } name && !names.Add(name))
                {
                    int n = 1;
                    while (!names.Add(name + "_" + n.ToString(CultureInfo.InvariantCulture)))
                        n++;
                    alias = name + "_" + n.ToString(CultureInfo.InvariantCulture);
                }
                text.Append(i == 0 ? "" : ", ").Append(Operand(expression, SqlOperatorKind.None));
                if (alias is not null)
                    text.Append(" AS ").Append(dialect.Quote(alias));
            }

            if (select.Source is not null)
                text.Append(" FROM ").Append(Source(select.Source));
            if (select.Predicate is not null)
                text.Append(" WHERE ").Append(Condition(select.Predicate, SqlOperatorKind.None));
            if (select.GroupBy.Count > 0)
                text.Append(" GROUP BY ").Append(List(select.GroupBy));
            HashSet<(string, string)> keys = DerivedKeys(select);
            if (select.Having is not null)
                text.Append(" HAVING ").Append(Condition(Aggregated(select.Having, keys), SqlOperatorKind.None));
            Orderings(
                text,
                keys.Count == 0
                    ? select.Orderings
                    :
                    [
                        .. select.Orderings.Select(ordering =>
                            ordering with
                            {
                                Expression = Aggregated(ordering.Expression, keys),
                            }
                        ),
                    ],
                " ORDER BY "
            );

            if (top)
                return text.ToString();
            if (dialect.PagesWithTop && select.Offset is not null && select.Orderings.Count == 0)
                text.Append(" ORDER BY ").Append(dialect.NoOrdering);
            string? limit = select.Limit is null ? null : Operand(select.Limit, SqlOperatorKind.None);
            string? offset = select.Offset is null ? null : Operand(select.Offset, SqlOperatorKind.None);
            return text.Append(dialect.Paging(limit, offset)).ToString();
        }

        // The select as a server that pages with TOP takes it: no ordering that orders nothing, a row limit beside an offset
        // that may be 0 (FETCH refuses 0, and Paging reads 1 in its place) kept by the filter, and a distinct select's
        // offset, whose ORDER BY could name no column, over a derived table.
        private static SelectExpression Orderable(SelectExpression select, bool outermost)
        {
            bool paged = select.Limit is not null || select.Offset is not null;
            List<SqlOrdering> orderings =
                paged || outermost ? [.. select.Orderings.Where(ordering => SqlNodes.ReadsRow(ordering.Expression))] : [];
            select = select with { Orderings = orderings };
            if (select.Offset is null)
                return select;
            if (select.Distinct && orderings.Count == 0)
            {
                const string alias = "d";
                var inner = new SqlProjection[select.Projection.Count];
                var outer = new SqlProjection[select.Projection.Count];
                for (int i = 0; i < inner.Length; i++)
                {
                    (SqlExpression item, string? name) = select.Projection[i];
                    string column = "c" + i.ToString(CultureInfo.InvariantCulture);
                    inner[i] = new SqlProjection(item, column);
                    outer[i] = new SqlProjection(
                        new SqlColumnRef(alias, column, item.Kind, item.StoreType, item.MayBeNull),
                        name ?? (item as SqlColumnRef)?.Name
                    );
                }
                select = new SelectExpression(
                    new SqlDerivedSource(select with { Limit = null, Offset = null, Projection = inner }, alias),
                    null,
                    [],
                    select.Limit,
                    select.Offset,
                    false,
                    outer
                );
            }
            if (select.Limit is not SqlParameter limit)
                return select;
            var some = new SqlBinary(
                SqlOperator.Greater,
                limit,
                new SqlLiteral(SqlLiteralKind.Zero),
                ScalarKind.Boolean,
                "boolean",
                false
            );
            return select with
            {
                Predicate = select.Predicate is { } kept
                    ? new SqlBinary(SqlOperator.And, kept, some, ScalarKind.Boolean, "boolean", kept.MayBeNull)
                    : some,
            };
        }

        // The computed columns of the derived table a grouped select reads, which a merged derived table hides from the
        // select's HAVING and ORDER BY outside an aggregate.
        private HashSet<(string, string)> DerivedKeys(SelectExpression select)
        {
            HashSet<(string, string)> keys = [];
            if (!dialect.MergesDerivedTables || select.GroupBy.Count == 0 || select.Source is not SqlDerivedSource derived)
                return keys;
            foreach (SqlProjection item in derived.Select.Projection)
            {
                if (item.Alias is { } alias && item.Expression is not SqlColumnRef)
                    keys.Add((derived.Alias, alias));
            }
            return keys;
        }

        // MIN of a key column is its value, since the key is constant over a group.
        private static SqlExpression Aggregated(SqlExpression expression, HashSet<(string, string)> keys) =>
            keys.Count == 0
                ? expression
                : expression switch
                {
                    SqlColumnRef column when keys.Contains((column.Table, column.Name)) => new SqlAggregate(
                        SqlAggregateKind.Min,
                        column,
                        column.Kind,
                        column.StoreType,
                        column.MayBeNull
                    ),
                    SqlBinary binary => binary with
                    {
                        Left = Aggregated(binary.Left, keys),
                        Right = Aggregated(binary.Right, keys),
                    },
                    SqlUnary unary => unary with { Operand = Aggregated(unary.Operand, keys) },
                    SqlCast cast => cast with { Operand = Aggregated(cast.Operand, keys) },
                    SqlCoalesce coalesce => coalesce with
                    {
                        Arguments = [.. coalesce.Arguments.Select(a => Aggregated(a, keys))],
                    },
                    SqlCase sqlCase => sqlCase with
                    {
                        Branches =
                        [
                            .. sqlCase.Branches.Select(b => new SqlWhen(Aggregated(b.When, keys), Aggregated(b.Then, keys))),
                        ],
                        Else = Aggregated(sqlCase.Else, keys),
                    },
                    SqlStringFunction function => function with
                    {
                        Arguments = [.. function.Arguments.Select(a => Aggregated(a, keys))],
                    },
                    SqlLike like => like with { Match = Aggregated(like.Match, keys), Pattern = Aggregated(like.Pattern, keys) },
                    SqlDatePart part => part with { Operand = Aggregated(part.Operand, keys) },
                    SqlDateTruncate truncate => truncate with { Operand = Aggregated(truncate.Operand, keys) },
                    SqlAtUtc utc => utc with { Operand = Aggregated(utc.Operand, keys) },
                    _ => expression,
                };

        public string Update(UpdateExpression update)
        {
            bool keyed = Keyed(update.Predicate, update.Source, update.SourceAlias, update.Keys);
            if (update.Setters.Count == 0)
                throw new InvalidOperationException("A bulk update sets at least one column.");

            string target = Target(update.Table, update.Alias);
            // Placeholders are numbered as they are generated, so the parts are generated in the order of the text.
            string? source = keyed && dialect.KeyedSourceBeforeSet ? Select(update.Source!, SelectPlace.Derived) : null;
            var set = new StringBuilder();
            IReadOnlyList<SqlSetter> setters = dialect.OrderSetters(update, keyed);
            for (int i = 0; i < setters.Count; i++)
            {
                SqlSetter setter = setters[i];
                set.Append(i == 0 ? "" : ", ")
                    .Append(dialect.SetColumn(dialect.Quote(update.Alias), setter.Column.Name, keyed))
                    .Append(" = ")
                    .Append(Operand(setter.Value, SqlOperatorKind.None));
            }

            if (keyed)
            {
                source ??= Select(update.Source!, SelectPlace.Derived);
                string alias = dialect.Quote(update.SourceAlias!);
                return dialect.KeyedUpdate(
                    target,
                    dialect.Quote(update.Alias),
                    set.ToString(),
                    source,
                    alias,
                    KeyConditions(update.Alias, alias, update.Keys)
                );
            }

            return dialect.DirectUpdate(target, dialect.Quote(update.Alias), set.ToString(), Where(update.Predicate));
        }

        public string Delete(DeleteExpression delete)
        {
            string target = Target(delete.Table, delete.Alias);
            if (Keyed(delete.Predicate, delete.Source, delete.SourceAlias, delete.Keys))
            {
                string source = Select(delete.Source!, SelectPlace.Derived);
                string alias = dialect.Quote(delete.SourceAlias!);
                return dialect.KeyedDelete(
                    target,
                    dialect.Quote(delete.Alias),
                    source,
                    alias,
                    KeyConditions(delete.Alias, alias, delete.Keys)
                );
            }

            return dialect.DirectDelete(target, dialect.Quote(delete.Alias), Where(delete.Predicate));
        }

        // A half-built keyed node written as a direct one would change every row of the table.
        private static bool Keyed(
            SqlExpression? predicate,
            SelectExpression? source,
            string? sourceAlias,
            IReadOnlyList<SqlKeyPair> keys
        )
        {
            bool keyed = source is not null && sourceAlias is not null && keys.Count > 0 && predicate is null;
            if (!keyed && (source is not null || sourceAlias is not null || keys.Count > 0))
            {
                throw new InvalidOperationException(
                    "A bulk statement is direct, with at most a predicate, or keyed, with a source, its alias and its key pairs."
                );
            }

            return keyed;
        }

        private string Target(SqlTable table, string alias) => dialect.Table(table) + " AS " + dialect.Quote(alias);

        private string Where(SqlExpression? predicate) =>
            predicate is null ? "" : " WHERE " + Condition(predicate, SqlOperatorKind.None);

        private string KeyConditions(string target, string sourceAlias, IReadOnlyList<SqlKeyPair> keys)
        {
            var text = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                text.Append(i == 0 ? "" : " AND ")
                    .Append(dialect.Quote(target))
                    .Append('.')
                    .Append(dialect.Quote(keys[i].Target.Name))
                    .Append(" = ")
                    .Append(sourceAlias)
                    .Append('.')
                    .Append(dialect.Quote(keys[i].SourceColumn));
            }

            return text.ToString();
        }

        // C#'s order puts null first, ascending, and last, descending.
        private void Orderings(StringBuilder text, IReadOnlyList<SqlOrdering> orderings, string keyword)
        {
            HashSet<string>? written = dialect.PagesWithTop ? new(StringComparer.Ordinal) : null;
            for (int i = 0; i < orderings.Count; i++)
            {
                SqlOrdering ordering = orderings[i];
                string key = Operand(ordering.Expression, SqlOperatorKind.None);
                if (written?.Add(key) == false)
                    continue;
                text.Append(i == 0 ? keyword : ", ").Append(key);
                if (ordering.Descending)
                    text.Append(" DESC");
                text.Append(dialect.NullOrdering(ordering.Descending, ordering.Expression.MayBeNull));
            }
        }

        // A derived table's select has aliases of its own: only one select's sources must not repeat one.
        private string Source(SqlSource source) => Source(source, []);

        private string Source(SqlSource source, HashSet<string> aliases)
        {
            if (source is SqlJoinSource join)
            {
                string left = Source(join.Left, aliases);
                string right = Source(join.Right, aliases);
                if (join.Right is SqlJoinSource)
                    right = "(" + right + ")";
                string keyword = join.Kind switch
                {
                    SqlJoinKind.Inner => " INNER JOIN ",
                    SqlJoinKind.Left => " LEFT JOIN ",
                    SqlJoinKind.Cross => " CROSS JOIN ",
                    SqlJoinKind.CrossApply => " CROSS APPLY ",
                    _ => throw new UnreachableException(),
                };
                return join.On is null
                    ? left + keyword + right
                    : left + keyword + right + " ON " + Condition(join.On, SqlOperatorKind.None);
            }

            if (!aliases.Add(source.Alias))
                throw new InvalidOperationException($"The alias {source.Alias} names two sources of one select.");
            return source switch
            {
                SqlTableSource table => dialect.Table(table.Table) + " AS " + dialect.Quote(table.Alias),
                SqlDerivedSource derived => "("
                    + Select(derived.Select, SelectPlace.Derived)
                    + ") AS "
                    + dialect.Quote(derived.Alias),
                SqlRawSource raw => "(" + Raw(raw) + ") AS " + dialect.Quote(raw.Alias),
                SqlSetSource set => "("
                    + SetOperand(set.Left)
                    + " "
                    + dialect.SetOperator(set.Kind)
                    + " "
                    + SetOperand(set.Right)
                    + ") AS "
                    + dialect.Quote(set.Alias),
                _ => throw new UnreachableException(),
            };
        }

        // A server that pages with TOP takes no ORDER BY in an operand, so a paged one is read as a derived table.
        private string SetOperand(SelectExpression select)
        {
            string text = Select(select, SelectPlace.Derived);
            return dialect.SetOperand(
                dialect.PagesWithTop && (select.Limit is not null || select.Offset is not null)
                    ? "SELECT * FROM (" + text + ") AS " + dialect.Quote("d")
                    : text
            );
        }

        // A hole is a bare placeholder: the caller's text decides its type, and writes a cast itself where needed.
        public string Raw(SqlRawSource source)
        {
            var text = new StringBuilder();
            foreach (RawSegment segment in source.Segments)
            {
                switch (segment)
                {
                    case RawText piece:
                        text.Append(piece.Text);
                        break;
                    case RawHole hole:
                        text.Append(dialect.Placeholder(Number(source.Holes[hole.Index])));
                        break;
                    default:
                        throw new UnreachableException();
                }
            }
            return text.ToString();
        }

        // The operand's text, parenthesised when it binds less tightly than its place needs.
        // A strict place needs an operand binding more tightly than its kind.
        private string Operand(SqlExpression expression, SqlOperatorKind place, bool strict = false)
        {
            string text = Expression(expression, out SqlOperatorKind precedence);
            int needed = dialect.Precedence(place) + (strict ? 1 : 0);
            return dialect.Precedence(precedence) < needed ? "(" + text + ")" : text;
        }

        // The operand's text where a condition stands, parenthesised as Operand does.
        private string Condition(SqlExpression expression, SqlOperatorKind place, bool strict = false)
        {
            if (!dialect.SeparatesPredicates)
                return Operand(expression, place, strict);
            SqlOperatorKind precedence = SqlOperatorKind.Comparison;
            string text = expression switch
            {
                _ when SqlNodes.IsPredicate(expression) => Text(expression, out precedence),
                SqlLiteral { Literal: SqlLiteralKind.True or SqlLiteralKind.False } literal => dialect.ConstantCondition(
                    literal.Literal == SqlLiteralKind.True
                ),
                _ => Operand(expression, SqlOperatorKind.Comparison, strict: true) + " = " + dialect.BooleanValue(true),
            };
            int needed = dialect.Precedence(place) + (strict ? 1 : 0);
            return dialect.Precedence(precedence) < needed ? "(" + text + ")" : text;
        }

        private string Expression(SqlExpression expression, out SqlOperatorKind precedence)
        {
            if (dialect.SeparatesPredicates)
            {
                precedence = SqlOperatorKind.Primary;
                if (SqlNodes.IsPredicate(expression))
                    return dialect.PredicateValue(Condition(expression, SqlOperatorKind.None), expression.MayBeNull);
                // The null semantics' two-valued form of a predicate that can be unknown.
                if (
                    expression is SqlCoalesce { Arguments: [{ } test, SqlLiteral { Literal: SqlLiteralKind.False }] }
                    && SqlNodes.IsPredicate(test)
                )
                    return dialect.PredicateValue(Condition(test, SqlOperatorKind.None), mayBeNull: false);
            }
            return Text(expression, out precedence);
        }

        private string Text(SqlExpression expression, out SqlOperatorKind precedence)
        {
            precedence = SqlOperatorKind.Primary;
            switch (expression)
            {
                case SqlColumnRef column:
                    return dialect.Quote(column.Table) + "." + dialect.Quote(column.Name);
                case SqlParameter parameter:
                {
                    string cast = ParameterCast(parameter);
                    precedence = cast.Length == 0 ? SqlOperatorKind.Primary : SqlOperatorKind.Cast;
                    return dialect.Placeholder(Number(parameter)) + cast;
                }
                case SqlLiteral literal:
                    return Literal(literal.Literal);
                case SqlBinary binary:
                    return Binary(binary, out precedence);
                case SqlUnary unary:
                    return Unary(unary, out precedence);
                case SqlStringFunction function:
                {
                    IReadOnlyList<int>? occurrences = dialect.StringFunctionOccurrences(function.Operation);
                    var arguments = new string[occurrences?.Count ?? function.Arguments.Count];
                    for (int i = 0; i < arguments.Length; i++)
                        arguments[i] = Operand(function.Arguments[occurrences?[i] ?? i], SqlOperatorKind.None);
                    precedence = dialect.StringFunctionCompares(function.Operation)
                        ? SqlOperatorKind.Comparison
                        : SqlOperatorKind.Primary;
                    return dialect.StringFunction(function.Operation, arguments);
                }
                case SqlLike like:
                {
                    precedence = SqlOperatorKind.Like;
                    string match = Operand(like.Match, SqlOperatorKind.Like, strict: true);
                    return dialect.Like(match, Operand(like.Pattern, SqlOperatorKind.Like, strict: true));
                }
                case SqlAny { Array: SqlParameter list } any when dialect.PlaceholderMode == SqlPlaceholderMode.PerOccurrence:
                {
                    precedence = SqlOperatorKind.In;
                    int before = Placeholders.Count;
                    string item = Operand(any.Item, SqlOperatorKind.In, strict: true);
                    if (item.Contains(ListOpen, StringComparison.Ordinal))
                        throw NestedList();
                    int itemHoles = Placeholders.Count - before;
                    Lists.Add(new SqlListHole(Number(list) - 1, itemHoles));
                    return ListOpen + item + ListClose;
                }
                case SqlAny { Array: SqlParameter list } any when dialect.ExpandsLists:
                {
                    precedence = SqlOperatorKind.In;
                    string item = Operand(any.Item, SqlOperatorKind.In, strict: true);
                    if (item.Contains(ListOpen, StringComparison.Ordinal))
                        throw NestedList();
                    int at = listParameters.FindIndex(known => known.Key == list.Key && known.StoreType == list.StoreType);
                    if (at < 0)
                    {
                        at = listParameters.Count;
                        listParameters.Add(list);
                    }
                    Lists.Add(new SqlListHole(at, 0) { Item = ColumnOf(any.Item), Kind = list.Kind });
                    string index = (Lists.Count - 1).ToString(CultureInfo.InvariantCulture);
                    return ListOpen + index + ListIndexEnd + item + ListClose;
                }
                case SqlAny any:
                {
                    precedence = SqlOperatorKind.Comparison;
                    string item = Operand(any.Item, SqlOperatorKind.Comparison, strict: true);
                    string array = any.Array is SqlParameter elements
                        ? dialect.Placeholder(Number(elements)) + ArrayCast(elements)
                        : Operand(any.Array, SqlOperatorKind.None);
                    return dialect.Any(item, array);
                }
                case SqlCase sqlCase:
                {
                    var text = new StringBuilder("CASE");
                    foreach (SqlWhen branch in sqlCase.Branches)
                    {
                        text.Append(" WHEN ").Append(Condition(branch.When, SqlOperatorKind.None));
                        text.Append(" THEN ").Append(Operand(branch.Then, SqlOperatorKind.None));
                    }

                    return text.Append(" ELSE ").Append(Operand(sqlCase.Else, SqlOperatorKind.None)).Append(" END").ToString();
                }
                case SqlCoalesce coalesce:
                    return (IsSubqueryDefault(coalesce) ? dialect.SubqueryDefault : "COALESCE")
                        + "("
                        + List(coalesce.Arguments)
                        + ")";
                case SqlExists exists:
                    return "EXISTS (" + Select(exists.Select, SelectPlace.Subquery) + ")";
                case SqlScalarSubquery subquery:
                    return "(" + Select(subquery.Select, SelectPlace.Subquery) + ")";
                case SqlCast cast when !dialect.NeedsCast(cast.Operand.Kind, cast.TargetType):
                    return Expression(cast.Operand, out precedence);
                case SqlCast cast:
                    precedence = SqlOperatorKind.Cast;
                    return dialect.CastFrom(
                        cast.Operand.Kind,
                        Operand(cast.Operand, dialect.CastIsCall ? SqlOperatorKind.None : SqlOperatorKind.Cast),
                        cast.TargetType
                    );
                case SqlAggregate aggregate:
                    return Aggregate(aggregate, out precedence);
                case SqlDatePart part:
                    precedence = SqlOperatorKind.Cast;
                    return dialect.DatePart(part.Field, Operand(part.Operand, SqlOperatorKind.None));
                case SqlDateTruncate truncate:
                    return dialect.DateTruncate(
                        Operand(truncate.Operand, SqlOperatorKind.None),
                        truncate.Utc,
                        truncate.StoreType
                    );
                case SqlAtUtc utc:
                    precedence = SqlOperatorKind.At;
                    return dialect.AtUtc(Operand(utc.Operand, SqlOperatorKind.At, strict: true));
                case SqlRowNumber rowNumber:
                {
                    var text = new StringBuilder("ROW_NUMBER() OVER (");
                    if (rowNumber.PartitionBy.Count > 0)
                        text.Append("PARTITION BY ").Append(List(rowNumber.PartitionBy));
                    string keyword = rowNumber.PartitionBy.Count > 0 ? " ORDER BY " : "ORDER BY ";
                    if (dialect.PagesWithTop && rowNumber.OrderBy.Count == 0)
                        text.Append(keyword).Append(dialect.NoOrdering);
                    Orderings(text, rowNumber.OrderBy, keyword);
                    return text.Append(')').ToString();
                }
                default:
                    throw new UnreachableException();
            }
        }

        private NotSupportedException NestedList() =>
            new($"{dialect.ProductName} does not translate a list Contains whose item holds another list Contains.");

        // What a comparison's other side tells of its parameter: a column, or an expression's store type alone.
        private static SqlColumn ColumnOf(SqlExpression expression) =>
            expression is SqlColumnRef column
                ? new SqlColumn(column.Name, column.StoreType, column.Kind) { Collation = column.Collation }
                : new SqlColumn("", expression.StoreType, expression.Kind);

        // An equality of an expression with a parameter, where the dialect writes one of its own.
        private string? ParameterEquality(
            SqlExpression left,
            SqlExpression right,
            SqlEquality equality,
            out SqlOperatorKind precedence
        )
        {
            precedence = SqlOperatorKind.Comparison;
            if (!dialect.WritesParameterEquality || left is SqlParameter == right is SqlParameter)
                return null;
            string leftText = Operand(left, SqlOperatorKind.Comparison, strict: true);
            string rightText = Operand(right, SqlOperatorKind.Comparison, strict: true);
            SqlText? special =
                left is SqlParameter
                    ? dialect.ParameterEquality(ColumnOf(right), rightText, leftText, equality)
                    : dialect.ParameterEquality(ColumnOf(left), leftText, rightText, equality);
            precedence = special?.Precedence ?? precedence;
            return special?.Text;
        }

        private static List<SqlExpression> ConcatOperands(SqlExpression expression) =>
            expression is SqlBinary { Operator: SqlOperator.Concat } concat
                ? [.. ConcatOperands(concat.Left), .. ConcatOperands(concat.Right)]
                : [expression];

        private string Binary(SqlBinary binary, out SqlOperatorKind precedence)
        {
            (SqlExpression Left, SqlExpression Right)? nullSafe = dialect.NullSafeEqualityInQueries ? NullSafe(binary) : null;
            // Placeholders numbered by appearance would be taken twice by a text that is then not used.
            if (dialect.PlaceholderMode == SqlPlaceholderMode.Numbered)
            {
                SqlEquality? equality =
                    nullSafe is not null ? SqlEquality.NullSafe
                    : binary.Operator == SqlOperator.Equal ? SqlEquality.Equal
                    : binary.Operator == SqlOperator.NotEqual ? SqlEquality.NotEqual
                    : null;
                if (
                    equality is { } form
                    && ParameterEquality(nullSafe?.Left ?? binary.Left, nullSafe?.Right ?? binary.Right, form, out precedence)
                        is { } special
                )
                    return special;
                if (dialect.FlattensConcat && binary.Operator == SqlOperator.Concat)
                {
                    precedence = SqlOperatorKind.Other;
                    List<SqlExpression> operands = ConcatOperands(binary);
                    return dialect.Concat([.. operands.Select(operand => Operand(operand, SqlOperatorKind.Other, strict: true))]);
                }
            }
            if (nullSafe is { } pair)
            {
                precedence = SqlOperatorKind.Comparison;
                return dialect.NullSafeEquals(
                    Operand(pair.Left, SqlOperatorKind.Comparison, strict: true),
                    Operand(pair.Right, SqlOperatorKind.Comparison, strict: true)
                );
            }

            precedence = binary.Operator switch
            {
                SqlOperator.Or => SqlOperatorKind.Or,
                SqlOperator.And => SqlOperatorKind.And,
                SqlOperator.Add or SqlOperator.Subtract => SqlOperatorKind.Additive,
                SqlOperator.Multiply or SqlOperator.Divide or SqlOperator.Modulo => SqlOperatorKind.Multiplicative,
                SqlOperator.Concat => SqlOperatorKind.Other,
                _ => SqlOperatorKind.Comparison,
            };

            // AND and OR associate; arithmetic and concatenation associate to the left; comparisons do not associate.
            bool nonAssociative = precedence == SqlOperatorKind.Comparison || dialect.NonAssociative(precedence);
            bool leftStrict = nonAssociative;
            bool rightStrict = nonAssociative || precedence is not (SqlOperatorKind.And or SqlOperatorKind.Or);
            if (precedence is SqlOperatorKind.And or SqlOperatorKind.Or)
            {
                return Condition(binary.Left, precedence, leftStrict)
                    + " "
                    + Symbol(binary.Operator)
                    + " "
                    + Condition(binary.Right, precedence, rightStrict);
            }
            bool arithmetic = precedence is SqlOperatorKind.Additive or SqlOperatorKind.Multiplicative;
            string leftText = Operand(arithmetic ? ArithmeticOperand(binary.Left) : binary.Left, precedence, leftStrict);
            string rightText = Operand(arithmetic ? ArithmeticOperand(binary.Right) : binary.Right, precedence, rightStrict);
            return binary.Operator switch
            {
                SqlOperator.Concat => dialect.Concat([leftText, rightText]),
                SqlOperator.Divide => dialect.Divide(leftText, rightText, IsInteger(binary.Left) && IsInteger(binary.Right)),
                _ => leftText + " " + Symbol(binary.Operator) + " " + rightText,
            };
        }

        // The null semantics' C# ==: a = b OR (a IS NULL AND b IS NULL), its comparison maybe COALESCE(a = b, FALSE).
        private static (SqlExpression Left, SqlExpression Right)? NullSafe(SqlBinary binary)
        {
            if (
                binary
                is not {
                    Operator: SqlOperator.Or,
                    Right: SqlBinary
                    {
                        Operator: SqlOperator.And,
                        Left: SqlUnary { Operator: SqlUnaryOperator.IsNull } leftNull,
                        Right: SqlUnary { Operator: SqlUnaryOperator.IsNull } rightNull,
                    },
                }
            )
                return null;
            SqlExpression comparison = binary.Left
                is SqlCoalesce { Arguments: [{ } first, SqlLiteral { Literal: SqlLiteralKind.False }] }
                ? first
                : binary.Left;
            return
                comparison is SqlBinary { Operator: SqlOperator.Equal } equal
                && equal.Left == leftNull.Operand
                && equal.Right == rightNull.Operand
                ? (equal.Left, equal.Right)
                : null;
        }

        private static bool IsSubqueryDefault(SqlCoalesce coalesce)
        {
            if (coalesce.Arguments is not [var value, SqlLiteral])
                return false;
            while (value is SqlCast cast)
                value = cast.Operand;
            return value is SqlScalarSubquery;
        }

        private string Unary(SqlUnary unary, out SqlOperatorKind precedence)
        {
            switch (unary.Operator)
            {
                case SqlUnaryOperator.Not:
                    precedence = SqlOperatorKind.Not;
                    return unary.Operand is SqlExists exists
                        ? "NOT EXISTS (" + Select(exists.Select, SelectPlace.Subquery) + ")"
                        : "NOT (" + Condition(unary.Operand, SqlOperatorKind.None) + ")";
                case SqlUnaryOperator.Negate:
                    precedence = SqlOperatorKind.Unary;
                    return "-" + Operand(ArithmeticOperand(unary.Operand), SqlOperatorKind.Unary, strict: true);
                case SqlUnaryOperator.IsNull:
                    precedence = SqlOperatorKind.Is;
                    return Operand(unary.Operand, SqlOperatorKind.Is, strict: true) + " IS NULL";
                default:
                    precedence = SqlOperatorKind.Is;
                    return Operand(unary.Operand, SqlOperatorKind.Is, strict: true) + " IS NOT NULL";
            }
        }

        // SUM is COALESCE(SUM(x), 0) so an empty set sums to 0, and SUM and AVG are cast to the result kind's written
        // type, since the server widens them (SUM of integer is bigint, AVG of integer numeric). AVG of an integer kind
        // averages in double precision, as C# does. MIN and MAX keep their operand's type: the select-list rule casts them.
        private string Aggregate(SqlAggregate aggregate, out SqlOperatorKind precedence)
        {
            precedence = SqlOperatorKind.Primary;
            if (aggregate.Operand is not { } operand)
            {
                if (aggregate.Aggregate != SqlAggregateKind.Count)
                    throw new InvalidOperationException($"{aggregate.Aggregate} needs an operand: only COUNT(*) has none.");
                if (aggregate.Distinct)
                    throw new InvalidOperationException("COUNT(DISTINCT …) needs an operand.");
                return dialect.CountFunction + (aggregate.Filter is null ? "(*)" : "(" + Argument(aggregate, null) + ")");
            }
            string written = dialect.WrittenType(aggregate.Kind);
            switch (aggregate.Aggregate)
            {
                case SqlAggregateKind.Sum:
                {
                    string sum = "COALESCE(SUM(" + Argument(aggregate, Computed(operand)) + "), 0)";
                    if (!dialect.NeedsCast(aggregate.Kind, written))
                        return sum;
                    precedence = SqlOperatorKind.Cast;
                    return dialect.CastFrom(aggregate.Kind, sum, written);
                }
                case SqlAggregateKind.Average:
                {
                    string inner;
                    if (operand.Kind is ScalarKind.Int16 or ScalarKind.Int32 or ScalarKind.Int64)
                    {
                        string average = dialect.WrittenType(ScalarKind.Double);
                        inner = "AVG(" + Argument(aggregate, new SqlCast(operand, average, ScalarKind.Double)) + ")";
                        if (written == average)
                            return inner;
                    }
                    else
                    {
                        inner = "AVG(" + Argument(aggregate, Computed(operand)) + ")";
                        if (!dialect.NeedsCast(aggregate.Kind, written))
                            return inner;
                    }

                    precedence = SqlOperatorKind.Cast;
                    return dialect.CastFrom(aggregate.Kind, inner, written);
                }
                default:
                    string name = aggregate.Aggregate switch
                    {
                        SqlAggregateKind.Count => dialect.CountFunction,
                        SqlAggregateKind.Min => "MIN",
                        _ => "MAX",
                    };
                    return name + "(" + Argument(aggregate, operand) + ")";
            }
        }

        // The filter is written before the operand, so placeholders stay numbered by first appearance. A filtered
        // COUNT(*) counts the literal 1 of each row the filter keeps.
        private string Argument(SqlAggregate aggregate, SqlExpression? operand)
        {
            string? when = aggregate.Filter is { } filter ? Condition(filter, SqlOperatorKind.None) : null;
            string text = operand is null ? Literal(SqlLiteralKind.One) : Operand(operand, SqlOperatorKind.None);
            if (when is not null)
                text = "CASE WHEN " + when + " THEN " + text + " END";
            return aggregate.Distinct ? "DISTINCT " + text : text;
        }

        // A DateTime parameter is never cast: its written type follows its Kind.
        private string ParameterCast(SqlParameter parameter) =>
            dialect.ParameterCast(new SqlColumn(string.Empty, parameter.StoreType, parameter.Kind));

        // A two-step element cast (::text::xid) becomes an array cast at each step (::text[]::xid[]).
        private string ArrayCast(SqlParameter elements)
        {
            string cast = ParameterCast(elements);
            if (cast.Length == 0)
                return cast;
            if (
                dialect.CastThrough(elements.StoreType) is { } via
                && cast.StartsWith("::" + via + "::", StringComparison.Ordinal)
            )
                return "::" + via + "[]" + cast[(via.Length + 2)..] + "[]";
            return cast + "[]";
        }

        // A column computed in its store type can differ from C#: a numeric-mapped int divided gives 2.5 where C# gives 2.
        private SqlExpression ArithmeticOperand(SqlExpression operand) =>
            Computed(operand) is { } computed && !ReferenceEquals(computed, operand) ? computed
            : operand is SqlColumnRef column && !dialect.IsWrittenType(column.Kind, column.StoreType)
                ? new SqlCast(Through(column, column.StoreType), dialect.WrittenType(column.Kind), column.Kind)
            : operand;

        // A parameter already has its value's own type, and arithmetic and casts the written one.
        private SqlExpression Computed(SqlExpression operand) =>
            operand switch
            {
                SqlCoalesce coalesce when coalesce.Arguments.Any(IsComputedElsewhere) => coalesce with
                {
                    Arguments = [.. coalesce.Arguments.Select(Computed)],
                },
                SqlCase sqlCase
                    when sqlCase.Branches.Any(b => IsComputedElsewhere(b.Then)) || IsComputedElsewhere(sqlCase.Else) =>
                    sqlCase with
                    {
                        Branches = [.. sqlCase.Branches.Select(branch => branch with { Then = Computed(branch.Then) })],
                        Else = Computed(sqlCase.Else),
                    },
                SqlColumnRef
                or SqlAggregate
                or SqlScalarSubquery when dialect.ComputedAs(operand.Kind, DerivedType(operand)) is { } type => new SqlCast(
                    operand,
                    type,
                    operand.Kind
                ),
                _ => operand,
            };

        private bool IsComputedElsewhere(SqlExpression operand) => !ReferenceEquals(Computed(operand), operand);

        private SqlExpression Through(SqlExpression expression, string storeType) =>
            dialect.CastThrough(storeType) is { } via ? new SqlCast(expression, via, ScalarKind.String) : expression;

        // A select-list value the driver cannot read in its derived store type is cast; COALESCE and CASE cast each branch.
        private SqlExpression ReadCast(SqlExpression expression) =>
            expression switch
            {
                SqlCoalesce coalesce => coalesce with { Arguments = [.. coalesce.Arguments.Select(ReadCast)] },
                SqlCase sqlCase => sqlCase with
                {
                    Branches = [.. sqlCase.Branches.Select(branch => branch with { Then = ReadCast(branch.Then) })],
                    Else = ReadCast(sqlCase.Else),
                },
                SqlBinary or SqlUnary { Operator: SqlUnaryOperator.Negate } when dialect.RecastsComputed(expression.Kind) =>
                    new SqlCast(expression, dialect.ReadType(expression.Kind), expression.Kind),
                not SqlParameter when dialect.ReadThrough(DerivedType(expression)) is { } type => new SqlCast(
                    expression,
                    type,
                    expression.Kind
                ),
                _ when dialect.Reads(expression.Kind, DerivedType(expression)) => expression,
                _ => new SqlCast(
                    Through(expression, DerivedType(expression)),
                    dialect.ReadType(expression.Kind),
                    expression.Kind
                ),
            };

        // The store type the server gives an expression: a column's, parameter's or cast's own; MIN and MAX their
        // operand's; arithmetic, functions and the other aggregates the kind's written type, after the operand casts.
        private string DerivedType(SqlExpression expression) =>
            expression switch
            {
                SqlColumnRef or SqlParameter or SqlLiteral or SqlCast or SqlDateTruncate or SqlAtUtc or SqlScalarSubquery =>
                    expression.StoreType,
                SqlAggregate { Aggregate: SqlAggregateKind.Min or SqlAggregateKind.Max, Operand: { } operand } => DerivedType(
                    operand
                ),
                _ => dialect.WrittenType(expression.Kind),
            };

        private string List(IReadOnlyList<SqlExpression> expressions)
        {
            var text = new StringBuilder();
            for (int i = 0; i < expressions.Count; i++)
                text.Append(i == 0 ? "" : ", ").Append(Operand(expressions[i], SqlOperatorKind.None));
            return text.ToString();
        }

        private static bool IsInteger(SqlExpression expression) =>
            expression.Kind is ScalarKind.Int16 or ScalarKind.Int32 or ScalarKind.Int64;

        private int Number(SqlParameter parameter)
        {
            if (dialect.PlaceholderMode == SqlPlaceholderMode.PerOccurrence)
            {
                Placeholders.Add(parameter);
                return Placeholders.Count;
            }

            if (!numbers.TryGetValue((parameter.Key, parameter.StoreType), out int number))
            {
                Placeholders.Add(parameter);
                number = Placeholders.Count;
                numbers.Add((parameter.Key, parameter.StoreType), number);
            }

            return number;
        }

        private string Literal(SqlLiteralKind literal) =>
            literal switch
            {
                SqlLiteralKind.Zero => "0",
                SqlLiteralKind.One => "1",
                SqlLiteralKind.Two => "2",
                SqlLiteralKind.UInt32Max => "4294967295",
                SqlLiteralKind.EmptyString => "''",
                SqlLiteralKind.True => dialect.BooleanValue(true),
                SqlLiteralKind.False => dialect.BooleanValue(false),
                _ => "NULL",
            };

        private static string Symbol(SqlOperator op) =>
            op switch
            {
                SqlOperator.Equal => "=",
                SqlOperator.NotEqual => "<>",
                SqlOperator.Less => "<",
                SqlOperator.LessOrEqual => "<=",
                SqlOperator.Greater => ">",
                SqlOperator.GreaterOrEqual => ">=",
                SqlOperator.And => "AND",
                SqlOperator.Or => "OR",
                SqlOperator.Add => "+",
                SqlOperator.Subtract => "-",
                SqlOperator.Multiply => "*",
                SqlOperator.Divide => "/",
                SqlOperator.Modulo => "%",
                _ => throw new UnreachableException(op.ToString()),
            };
    }

    // Where a select stands: only the outermost one's list is cast for reading, and only a derived table's columns need names.
    private enum SelectPlace
    {
        Outermost,
        Derived,
        Subquery,
    }
}

/// <summary>A text and how tightly its outermost operator binds.</summary>
[Experimental("DRDATA001")]
internal readonly record struct SqlText(string Text, SqlOperatorKind Precedence);

/// <summary>The comparisons of a column with a parameter that test equality.</summary>
[Experimental("DRDATA001")]
internal enum SqlEquality
{
    /// <summary><c>=</c>.</summary>
    Equal,

    /// <summary><c>&lt;&gt;</c>.</summary>
    NotEqual,

    /// <summary>Equal, or both NULL (<see cref="SqlDialect.NullSafeEquals"/>).</summary>
    NullSafe,
}

/// <summary>How a dialect numbers placeholders.</summary>
[Experimental("DRDATA001")]
internal enum SqlPlaceholderMode
{
    /// <summary>One numbered placeholder per distinct parameter, shared by its occurrences.</summary>
    Numbered,

    /// <summary>One placeholder per occurrence, in order of appearance.</summary>
    PerOccurrence,
}

/// <summary>The kinds of operator whose binding the writer compares, from the loosest to the tightest on PostgreSQL.</summary>
[Experimental("DRDATA001")]
internal enum SqlOperatorKind
{
    /// <summary>No operator: a place that takes any operand.</summary>
    None,

    /// <summary><c>OR</c>.</summary>
    Or,

    /// <summary><c>AND</c>.</summary>
    And,

    /// <summary><c>NOT</c>.</summary>
    Not,

    /// <summary><c>IS NULL</c>, <c>IS NOT NULL</c>.</summary>
    Is,

    /// <summary>A comparison operator.</summary>
    Comparison,

    /// <summary><c>LIKE</c>.</summary>
    Like,

    /// <summary><c>IN</c>.</summary>
    In,

    /// <summary>Any other operator, concatenation included.</summary>
    Other,

    /// <summary><c>+</c>, <c>-</c>.</summary>
    Additive,

    /// <summary><c>*</c>, <c>/</c>, <c>%</c>.</summary>
    Multiplicative,

    /// <summary><c>AT TIME ZONE</c>.</summary>
    At,

    /// <summary>Unary minus.</summary>
    Unary,

    /// <summary>A cast.</summary>
    Cast,

    /// <summary>A name, a placeholder, a literal, a call or a parenthesised expression.</summary>
    Primary,
}
