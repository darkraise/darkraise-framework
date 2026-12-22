using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>The mapping an expression carries (spec §3.6): its kind and store type, the enum it stores and its column.</summary>
/// <param name="Kind">The scalar kind.</param>
/// <param name="StoreType">The store type a parameter meeting the expression is written as.</param>
/// <param name="EnumType">The enum the expression stores, as member names when the kind is a string and as numbers otherwise.</param>
/// <param name="Column">The column the mapping comes from, as <c>Patron.Tier</c>; null when it comes from none.</param>
[Experimental("DRDATA001")]
internal readonly record struct SqlTyping(ScalarKind Kind, string StoreType, Type? EnumType, string? Column)
{
    /// <summary>Whether the expression stores an enum as its member names.</summary>
    public bool StoresText => EnumType is not null && Kind == ScalarKind.String;
}

/// <summary>A translated expression and its mapping.</summary>
/// <param name="Sql">The SQL node.</param>
/// <param name="EnumType">The enum the expression stores; null for none.</param>
/// <param name="Column">The column the mapping comes from, as <c>Patron.Tier</c>; null when it comes from none.</param>
[Experimental("DRDATA001")]
internal readonly record struct Mapped(SqlExpression Sql, Type? EnumType, string? Column)
{
    /// <summary>The mapping a parameter meeting this expression takes.</summary>
    public SqlTyping Typing => new(Sql.Kind, Sql.StoreType, EnumType, Column);

    /// <summary>A predicate, which carries no enum and no column.</summary>
    /// <param name="sql">The predicate's node.</param>
    /// <returns>The mapped predicate.</returns>
    public static Mapped Predicate(SqlExpression sql) => new(sql, null, null);
}

/// <summary>
/// Translates the body of an operator's lambda into a SQL expression (spec §3.6): members, values, comparisons, logic,
/// null checks, arithmetic and conversions, each SQL node carrying the mapping a parameter meeting it takes.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ExpressionTranslator
{
    /// <summary>The reason a refusal gives for an expression with no SQL form.</summary>
    public const string Untranslatable = "the expression cannot be translated to SQL.";

    private const string StringOverloads = "overloads taking a char, a StringComparison or a CultureInfo do not translate.";

    private const string ContainsForms =
        "Contains translates over an array, Enumerable.Contains(IEnumerable<T>, T), or the Contains(T) of List<T>, HashSet<T>, SortedSet<T>, ICollection<T>, IReadOnlySet<T>, ImmutableArray<T>, ImmutableList<T> or ImmutableHashSet<T>.";

    // Matched by generic type definition: an interface map would need members the trimmer may remove.
    private static readonly Type[] ContainsOwners =
    [
        typeof(List<>),
        typeof(HashSet<>),
        typeof(SortedSet<>),
        typeof(ICollection<>),
        typeof(IReadOnlySet<>),
        typeof(ImmutableArray<>),
        typeof(ImmutableList<>),
        typeof(ImmutableHashSet<>),
    ];

    // btrim's set is every character C#'s Trim() removes, not only the ASCII space btrim takes by default.
    private static readonly string Whitespace = BuildWhitespace();

    private readonly SqlDialect dialect;
    private readonly bool[] nullSlots;
    private readonly bool[] nullElements;
    private readonly bool sensitive;
    private readonly Dictionary<(ParameterKey, string), ParameterPlan> plans = [];
    private Func<Expression, Mapped?> bind = static _ => null;
    private Func<Expression, bool, SqlExpression?> nullTest = static (_, _) => null;

    /// <summary>Creates a translator for one query.</summary>
    /// <param name="dialect">The provider's dialect.</param>
    /// <param name="slots">The query's value slots.</param>
    /// <param name="nullPattern">Which of them hold null (<see cref="NullPattern"/>).</param>
    /// <param name="sensitive">Whether a printed expression may carry values (sensitive data logging).</param>
    public ExpressionTranslator(SqlDialect dialect, IReadOnlyList<ValueSlot> slots, ulong[] nullPattern, bool sensitive)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        this.dialect = dialect;
        nullSlots = NullPattern.NullSlots(slots, nullPattern);
        nullElements = NullPattern.NullElements(slots, nullPattern);
        this.sensitive = sensitive;
    }

    /// <summary>One plan per distinct parameter key and store type, in no particular order.</summary>
    public IReadOnlyCollection<ParameterPlan> Plans => plans.Values;

    /// <summary>Adds a parameter's plan; a second plan for the same key and store type is the first one.</summary>
    /// <param name="plan">The plan.</param>
    public void Plan(ParameterPlan plan) => plans.TryAdd((plan.Key, plan.StoreType), plan);

    /// <summary>Translates <paramref name="lambda"/>'s body.</summary>
    /// <param name="lambda">An operator's lambda.</param>
    /// <param name="binder">
    /// Translates the lambda's parameter and the members read from it; null for any other node.
    /// </param>
    /// <returns>The body's SQL expression and mapping.</returns>
    /// <exception cref="NotSupportedException">The body holds a form spec §3.6 does not translate.</exception>
    public Mapped Translate(LambdaExpression lambda, Func<Expression, Mapped?> binder)
    {
        ArgumentNullException.ThrowIfNull(lambda);
        return Translate(lambda.Body, binder);
    }

    /// <summary>Translates one part of an operator's lambda body, such as a member of a projection.</summary>
    /// <param name="body">The expression.</param>
    /// <param name="binder">Translates the lambda's parameter and the members read from it; null for any other node.</param>
    /// <param name="entityNullTest">
    /// The test that the entity a node reaches is absent (<c>true</c>, for <c>== null</c>) or present (<c>false</c>);
    /// null when the node reaches no entity.
    /// </param>
    /// <returns>The expression's SQL and mapping.</returns>
    /// <exception cref="NotSupportedException">The expression holds a form spec §3.6 does not translate.</exception>
    public Mapped Translate(
        Expression body,
        Func<Expression, Mapped?> binder,
        Func<Expression, bool, SqlExpression?>? entityNullTest = null
    )
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(binder);
        // A binder may translate a nested lambda through this translator, so the binder and null test found on entry are
        // restored on exit.
        Func<Expression, Mapped?> outerBind = bind;
        Func<Expression, bool, SqlExpression?> outerNullTest = nullTest;
        bind = binder;
        nullTest = entityNullTest ?? (static (_, _) => null);
        try
        {
            return Visit(body, null);
        }
        finally
        {
            bind = outerBind;
            nullTest = outerNullTest;
        }
    }

    /// <summary>
    /// Translates a value assigned to <paramref name="target"/>: it takes the target's mapping exactly as the right-hand
    /// side of an equality with it does (the parameter's store type, an enum by its storage, the column's
    /// <see cref="DateTimeKind"/>), and a value that is null is a parameter all the same.
    /// </summary>
    /// <param name="value">The value's expression.</param>
    /// <param name="target">The column written.</param>
    /// <param name="binder">Translates the lambda's parameter and the members read from it; null for any other node.</param>
    /// <param name="entityNullTest">As for <see cref="Translate(Expression, Func{Expression, Mapped?}, Func{Expression, bool, SqlExpression?}?)"/>.</param>
    /// <returns>The value's SQL and mapping.</returns>
    /// <exception cref="NotSupportedException">The value holds a form spec §3.6 does not translate.</exception>
    public Mapped TranslateAssigned(
        Expression value,
        Mapped target,
        Func<Expression, Mapped?> binder,
        Func<Expression, bool, SqlExpression?>? entityNullTest = null
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(binder);
        Func<Expression, Mapped?> outerBind = bind;
        Func<Expression, bool, SqlExpression?> outerNullTest = nullTest;
        bind = binder;
        nullTest = entityNullTest ?? (static (_, _) => null);
        try
        {
            Mapped assigned = Visit(StripEnum(value), target.Typing);
            SameEnumStorage(value, target, assigned);
            return assigned;
        }
        finally
        {
            bind = outerBind;
            nullTest = outerNullTest;
        }
    }

    private Mapped Visit(Expression node, SqlTyping? partner)
    {
        if (bind(node) is { } bound)
            return bound;
        return node switch
        {
            SlotExpression slot => Parameter(slot, partner),
            MemberExpression member => Member(member),
            BinaryExpression binary => Binary(binary),
            UnaryExpression unary => Unary(unary),
            ConditionalExpression conditional => Conditional(conditional),
            MethodCallExpression call => Call(call),
            _ => throw Refused(node, Untranslatable),
        };
    }

    private Mapped Bool(Expression node)
    {
        Mapped translated = Visit(node, null);
        return translated.Sql.Kind == ScalarKind.Boolean ? translated : throw Refused(node, Untranslatable);
    }

    // A value takes the mapping of what it meets, so the other side is translated first.
    private (Mapped Left, Mapped Right) Pair(Expression left, Expression right, Func<Mapped, SqlTyping> partnerOf)
    {
        if (left is SlotExpression && right is not SlotExpression)
        {
            Mapped second = Visit(right, null);
            return (Visit(left, partnerOf(second)), second);
        }
        Mapped first = Visit(left, null);
        return (first, Visit(right, partnerOf(first)));
    }

    private Mapped Parameter(SlotExpression slot, SqlTyping? partner, ValueTransform? pattern = null)
    {
        SqlTyping typing;
        if (partner is { } known)
            typing = known;
        else if (ScalarTypes.TryClassify(slot.ValueType, out ScalarType scalar))
            typing = new SqlTyping(scalar.Kind, dialect.WrittenType(scalar.Kind), scalar.EnumType, null);
        else
            throw Refused(slot, "the value has no type a parameter can carry.");

        ValueTransform transform = pattern ?? EnumTransform(typing);
        DateTimeKind? columnKind = ColumnKind(typing);
        var key = new ParameterKey(slot.Index, (int)transform);
        Plan(
            new ParameterPlan(key, transform, typing.Kind, typing.StoreType, typing.Column ?? QueryPrinter.Print(slot, sensitive))
            {
                ColumnKind = columnKind,
                EnumType = typing.EnumType,
                LikeWildcards = dialect.LikeWildcards,
            }
        );
        var parameter = new SqlParameter(key, typing.Kind, typing.StoreType, nullSlots[slot.Index]);
        return new Mapped(parameter, typing.EnumType, typing.Column);
    }

    private Mapped Member(MemberExpression member)
    {
        if (member.Expression is { } receiver && Nullable.GetUnderlyingType(receiver.Type) is not null)
        {
            switch (member.Member.Name)
            {
                case nameof(Nullable<int>.HasValue):
                    SqlExpression value = Visit(receiver, null).Sql;
                    return Mapped.Predicate(
                        new SqlUnary(SqlUnaryOperator.IsNotNull, value, ScalarKind.Boolean, "boolean", false)
                    );
                case nameof(Nullable<int>.Value):
                    return Visit(receiver, null);
            }
        }
        if (
            member is { Expression: { } text, Member.Name: nameof(string.Length) }
            && member.Member.DeclaringType == typeof(string)
        )
            return StringFunction(SqlStringOperation.Length, text);
        if (member.Expression is { } date && DateMember(member, date) is { } translated)
            return translated;
        throw Refused(member, Untranslatable);
    }

    // Spec §3.11: a timestamp with time zone is read at UTC, never in the session's zone. A Date result keeps the
    // operand's column, so a DateTime compared with it is checked against the result's store type.
    private Mapped? DateMember(MemberExpression member, Expression operand)
    {
        Type type = operand.Type;
        bool dateTime = type == typeof(DateTime) || type == typeof(DateTimeOffset);
        if (!dateTime && type != typeof(DateOnly) && type != typeof(TimeOnly))
            return null;
        string name = member.Member.Name;
        SqlDateField? field = name switch
        {
            nameof(DateTime.Year) when type != typeof(TimeOnly) => SqlDateField.Year,
            nameof(DateTime.Month) when type != typeof(TimeOnly) => SqlDateField.Month,
            nameof(DateTime.Day) when type != typeof(TimeOnly) => SqlDateField.Day,
            nameof(DateTime.DayOfYear) when type != typeof(TimeOnly) => SqlDateField.DayOfYear,
            nameof(DateTime.DayOfWeek) when type != typeof(TimeOnly) => SqlDateField.DayOfWeek,
            nameof(DateTime.Hour) when type != typeof(DateOnly) => SqlDateField.Hour,
            nameof(DateTime.Minute) when type != typeof(DateOnly) => SqlDateField.Minute,
            nameof(DateTime.Second) when type != typeof(DateOnly) => SqlDateField.Second,
            _ => null,
        };
        if (field is null && !(dateTime && name == nameof(DateTime.Date)))
            return null;

        Mapped value = Visit(operand, null);
        SqlExpression sql = value.Sql;
        bool utc = dateTime && dialect.DateTimeKindOf(sql.StoreType) == DateTimeKind.Utc;
        if (field is { } part)
        {
            var extracted = new SqlDatePart(part, utc ? new SqlAtUtc(sql) : sql);
            return new Mapped(extracted, part == SqlDateField.DayOfWeek ? typeof(DayOfWeek) : null, null);
        }
        if (type == typeof(DateTimeOffset))
            return new Mapped(new SqlDateTruncate(new SqlAtUtc(sql), Utc: false), null, value.Column);
        // A date holds no time of day, and date_trunc would read it through the session's zone.
        if (sql.StoreType == dialect.WrittenType(ScalarKind.DateOnly))
            return value;
        return new Mapped(new SqlDateTruncate(sql, utc), null, value.Column);
    }

    // DateOnly.FromDateTime(x): x::date, read at UTC for a timestamp with time zone.
    private Mapped FromDateTime(Expression operand)
    {
        SqlExpression sql = Visit(operand, null).Sql;
        if (dialect.DateTimeKindOf(sql.StoreType) == DateTimeKind.Utc)
            sql = new SqlAtUtc(sql);
        string date = dialect.WrittenType(ScalarKind.DateOnly);
        return new Mapped(new SqlCast(sql, date, ScalarKind.DateOnly), null, null);
    }

    private Mapped Binary(BinaryExpression binary)
    {
        switch (binary.NodeType)
        {
            case ExpressionType.AndAlso or ExpressionType.OrElse:
            {
                SqlExpression left = Bool(binary.Left).Sql;
                SqlExpression right = Bool(binary.Right).Sql;
                SqlOperator op = binary.NodeType == ExpressionType.AndAlso ? SqlOperator.And : SqlOperator.Or;
                return Mapped.Predicate(Logical(op, left, right));
            }
            case ExpressionType.Equal:
                return Compare(binary, binary.Left, binary.Right, SqlOperator.Equal);
            case ExpressionType.NotEqual:
                return Compare(binary, binary.Left, binary.Right, SqlOperator.NotEqual);
            case ExpressionType.LessThan:
                return Compare(binary, binary.Left, binary.Right, SqlOperator.Less);
            case ExpressionType.LessThanOrEqual:
                return Compare(binary, binary.Left, binary.Right, SqlOperator.LessOrEqual);
            case ExpressionType.GreaterThan:
                return Compare(binary, binary.Left, binary.Right, SqlOperator.Greater);
            case ExpressionType.GreaterThanOrEqual:
                return Compare(binary, binary.Left, binary.Right, SqlOperator.GreaterOrEqual);
            case ExpressionType.Add when binary.Type == typeof(string):
                return Concat([binary.Left, binary.Right]);
            case ExpressionType.Add:
                return Arithmetic(binary, SqlOperator.Add);
            case ExpressionType.Subtract:
                return Arithmetic(binary, SqlOperator.Subtract);
            case ExpressionType.Multiply:
                return Arithmetic(binary, SqlOperator.Multiply);
            case ExpressionType.Divide:
                return Arithmetic(binary, SqlOperator.Divide);
            case ExpressionType.Modulo:
                return Arithmetic(binary, SqlOperator.Modulo);
            case ExpressionType.Coalesce when binary.Conversion is null:
                return Coalesce(binary);
            default:
                throw Refused(binary, Untranslatable);
        }
    }

    private Mapped Compare(Expression node, Expression leftNode, Expression rightNode, SqlOperator op)
    {
        Expression left = StripEnum(leftNode);
        Expression right = StripEnum(rightNode);
        bool equality = op is SqlOperator.Equal or SqlOperator.NotEqual;
        if (equality && (IsNullSlot(left) || IsNullSlot(right)))
        {
            Expression operand = IsNullSlot(right) ? left : right;
            if (nullTest(operand, op == SqlOperator.Equal) is { } entityTest)
                return Mapped.Predicate(entityTest);
            SqlExpression tested = Visit(operand, null).Sql;
            SqlUnaryOperator test = op == SqlOperator.Equal ? SqlUnaryOperator.IsNull : SqlUnaryOperator.IsNotNull;
            return Mapped.Predicate(new SqlUnary(test, tested, ScalarKind.Boolean, "boolean", false));
        }
        if (left.Type == typeof(byte[]) || right.Type == typeof(byte[]))
            throw Refused(node, "C# compares byte arrays by reference: only == null and != null translate.");

        (Mapped l, Mapped r) = Pair(left, right, static mapped => mapped.Typing);
        SameEnumStorage(node, l, r);
        if (!equality && (l.Typing.StoresText || r.Typing.StoresText))
            throw Refused(
                node,
                "an enum stored as text has no order: <, <=, > and >= do not translate (its text order is not its numeric order)."
            );

        SqlExpression a = Unwidened(l.Sql);
        SqlExpression b = Unwidened(r.Sql);
        if (equality)
        {
            Comparable(node, a);
            Comparable(node, b);
        }
        return Mapped.Predicate(new SqlBinary(op, a, b, ScalarKind.Boolean, "boolean", a.MayBeNull || b.MayBeNull));
    }

    /// <summary>Refuses a value the database cannot compare as C# does, naming its column (spec A30).</summary>
    internal void Comparable(Expression node, SqlExpression value)
    {
        if (dialect.EqualityProblem(value.StoreType) is { } problem)
            throw Refused(node, (value is SqlColumnRef column ? "the column " + column.Name + ": " : "") + problem);
    }

    private void SameEnumStorage(Expression node, Mapped l, Mapped r)
    {
        if (l.EnumType is not null && r.EnumType is not null && l.Typing.StoresText != r.Typing.StoresText)
            throw Refused(node, "an enum stored as a number cannot be compared with one stored as text.");
        if ((l.Typing.StoresText || r.Typing.StoresText) && l.EnumType != r.EnumType)
            throw Refused(node, "an enum stored as text compares only with a value of its own type.");
    }

    private Mapped Arithmetic(BinaryExpression binary, SqlOperator op)
    {
        ScalarKind kind = NumericKind(binary);
        // x - trunc(x / y) * y rounds where C#'s remainder is exact, and numeric keeps only 15 digits of a double.
        if (op == SqlOperator.Modulo && kind is ScalarKind.Single or ScalarKind.Double)
            throw Refused(
                binary,
                $"% of a float or a double is not supported: {dialect.ProductName} has no remainder operator for real and double precision."
            );
        string written = dialect.WrittenType(kind);
        // The operands are computed in the written type (§3.10 casts a column to it), so a value is written as it too.
        (Mapped l, Mapped r) = Pair(binary.Left, binary.Right, _ => new SqlTyping(kind, written, null, null));
        return new Mapped(new SqlBinary(op, l.Sql, r.Sql, kind, written, l.Sql.MayBeNull || r.Sql.MayBeNull), null, null);
    }

    private Mapped Coalesce(BinaryExpression binary)
    {
        (Mapped l, Mapped r) = Pair(binary.Left, binary.Right, BranchTyping);
        Mapped mapping = binary.Left is SlotExpression ? r : l;
        (SqlExpression first, SqlExpression second, string type) = dialect.Branches(l.Sql, r.Sql, mapping.Sql.StoreType);
        var coalesce = new SqlCoalesce([first, second], mapping.Sql.Kind, type, l.Sql.MayBeNull && r.Sql.MayBeNull);
        return new Mapped(coalesce, mapping.EnumType, mapping.Column);
    }

    private Mapped Conditional(ConditionalExpression conditional)
    {
        SqlExpression test = Bool(conditional.Test).Sql;
        (Mapped a, Mapped b) = Pair(conditional.IfTrue, conditional.IfFalse, BranchTyping);
        Mapped mapping = conditional.IfTrue is SlotExpression ? b : a;
        (SqlExpression first, SqlExpression second, string type) = dialect.Branches(a.Sql, b.Sql, mapping.Sql.StoreType);
        var sqlCase = new SqlCase([new SqlWhen(test, first)], second, mapping.Sql.Kind, type, a.Sql.MayBeNull || b.Sql.MayBeNull);
        return new Mapped(sqlCase, mapping.EnumType, mapping.Column);
    }

    private SqlTyping BranchTyping(Mapped partner) =>
        dialect.ValueBeside(partner.Sql.StoreType) is { } type
            ? partner.Typing with
            {
                StoreType = type,
                Column = null,
            }
            : partner.Typing;

    private Mapped Unary(UnaryExpression unary)
    {
        switch (unary.NodeType)
        {
            case ExpressionType.Not when unary.Type == typeof(bool) || unary.Type == typeof(bool?):
                return Mapped.Predicate(Not(Bool(unary.Operand).Sql));
            case ExpressionType.Negate:
            {
                ScalarKind kind = NumericKind(unary);
                SqlExpression operand = Visit(unary.Operand, null).Sql;
                var negated = new SqlUnary(SqlUnaryOperator.Negate, operand, kind, dialect.WrittenType(kind), operand.MayBeNull);
                return new Mapped(negated, null, null);
            }
            case ExpressionType.Convert:
                return Conversion(unary);
            case ExpressionType.ConvertChecked:
                throw Refused(unary, "a checked conversion cannot be translated to SQL.");
            case ExpressionType.TypeAs:
                throw Refused(unary, "'as' cannot be translated to SQL.");
            default:
                throw Refused(unary, Untranslatable);
        }
    }

    // Spec §3.6 (decision 9): to the Nullable<T> of the same type and an enum to and from its underlying type are
    // transparent, C#'s implicit numeric conversions are casts, and every other conversion is refused.
    private Mapped Conversion(UnaryExpression convert)
    {
        Type from = convert.Operand.Type;
        Type plainFrom = Nullable.GetUnderlyingType(from) ?? from;
        Type plainTo = Nullable.GetUnderlyingType(convert.Type) ?? convert.Type;
        bool refused =
            (plainFrom != from && plainTo == convert.Type)
            || convert.Method is { } method && method.DeclaringType != typeof(decimal);
        if (!refused)
        {
            if (plainFrom == plainTo)
                return Visit(convert.Operand, null);
            if (plainFrom.IsEnum && plainTo == plainFrom.GetEnumUnderlyingType())
            {
                Mapped value = Visit(convert.Operand, null);
                if (value.EnumType is not null && !value.Typing.StoresText)
                    return value with { EnumType = null };
            }
            else if (plainTo.IsEnum && plainFrom == plainTo.GetEnumUnderlyingType())
            {
                Mapped value = Visit(convert.Operand, null);
                if (value.EnumType == plainTo)
                    return value;
            }
            else if (Widens(plainFrom, plainTo))
            {
                Mapped value = Visit(convert.Operand, null);
                ScalarKind kind = KindOf(plainTo);
                return new Mapped(new SqlCast(value.Sql, dialect.WrittenType(kind), kind), null, value.Column);
            }
        }
        throw Refused(
            convert,
            $"the conversion from {QueryPrinter.TypeName(from)} to {QueryPrinter.TypeName(convert.Type)} cannot be translated to SQL."
        );
    }

    private Mapped Call(MethodCallExpression call)
    {
        MethodInfo method = call.Method;
        if (method.Name == nameof(Equals) && method.ReturnType == typeof(bool))
            return EqualsCall(call);
        if (
            method.IsStatic
            && method.DeclaringType == typeof(string)
            && method.Name == nameof(string.IsNullOrEmpty)
            && call.Arguments.Count == 1
        )
        {
            SqlExpression value = Visit(call.Arguments[0], null).Sql;
            var isNull = new SqlUnary(SqlUnaryOperator.IsNull, value, ScalarKind.Boolean, "boolean", false);
            var length = new SqlStringFunction(
                SqlStringOperation.Length,
                [value],
                ScalarKind.Int32,
                dialect.WrittenType(ScalarKind.Int32),
                value.MayBeNull
            );
            var empty = new SqlBinary(
                SqlOperator.Equal,
                dialect.EqualityIgnoresTrailingSpaces ? length : value,
                new SqlLiteral(dialect.EqualityIgnoresTrailingSpaces ? SqlLiteralKind.Zero : SqlLiteralKind.EmptyString),
                ScalarKind.Boolean,
                "boolean",
                value.MayBeNull
            );
            return Mapped.Predicate(Logical(SqlOperator.Or, isNull, empty) with { MayBeNull = false });
        }
        if (
            method.IsStatic
            && method.DeclaringType == typeof(string)
            && method.Name == nameof(string.Concat)
            && call.Arguments.Count >= 2
            && call.Arguments.All(argument => argument.Type == typeof(string))
        )
        {
            return Concat(call.Arguments);
        }
        if (!method.IsStatic && method.DeclaringType == typeof(string) && call.Object is { } receiver)
            return StringCall(call, receiver);
        if (method.Name == nameof(Enumerable.Contains) && method.ReturnType == typeof(bool))
            return CollectionContains(call);
        if (
            method.DeclaringType == typeof(DateOnly)
            && method.Name == nameof(DateOnly.FromDateTime)
            && call.Arguments is [{ } dateTime]
            && dateTime.Type == typeof(DateTime)
        )
            return FromDateTime(dateTime);
        throw Refused(call, Untranslatable);
    }

    // C# concatenates null as the empty string, so a nullable operand is COALESCE(x, '').
    private Mapped Concat(IReadOnlyList<Expression> operands)
    {
        string text = dialect.WrittenType(ScalarKind.String);
        SqlExpression? result = null;
        foreach (Expression operand in operands)
        {
            SqlExpression value = Visit(operand, new SqlTyping(ScalarKind.String, text, null, null)).Sql;
            if (value.MayBeNull)
                value = new SqlCoalesce([value, new SqlLiteral(SqlLiteralKind.EmptyString)], ScalarKind.String, text, false);
            result = result is null ? value : new SqlBinary(SqlOperator.Concat, result, value, ScalarKind.String, text, false);
        }
        return new Mapped(result!, null, null);
    }

    private Mapped StringCall(MethodCallExpression call, Expression receiver)
    {
        bool none = call.Arguments.Count == 0;
        bool oneString = call.Arguments.Count == 1 && call.Arguments[0].Type == typeof(string);
        switch (call.Method.Name)
        {
            case nameof(string.Contains) when oneString:
                return StringTest(SqlStringOperation.Contains, receiver, call.Arguments[0], ValueTransform.None);
            case nameof(string.StartsWith) when oneString:
                return StringTest(SqlStringOperation.StartsWith, receiver, call.Arguments[0], ValueTransform.LikeStartsWith);
            case nameof(string.EndsWith) when oneString:
                return StringTest(SqlStringOperation.EndsWith, receiver, call.Arguments[0], ValueTransform.LikeEndsWith);
            case nameof(string.ToLower) when none:
                return StringFunction(SqlStringOperation.Lower, receiver);
            case nameof(string.ToUpper) when none:
                return StringFunction(SqlStringOperation.Upper, receiver);
            case nameof(string.Trim) when none:
                return StringFunction(SqlStringOperation.Trim, receiver);
            case nameof(string.Contains)
            or nameof(string.StartsWith)
            or nameof(string.EndsWith)
            or nameof(string.ToLower)
            or nameof(string.ToUpper)
            or nameof(string.Trim):
                throw Refused(call, StringOverloads);
            default:
                throw Refused(call, Untranslatable);
        }
    }

    // Contains is always strpos; StartsWith and EndsWith over a value are a LIKE over the escaped value, and over
    // anything else the dialect's function forms (spec §3.10).
    private Mapped StringTest(SqlStringOperation operation, Expression receiver, Expression argument, ValueTransform pattern)
    {
        if (operation != SqlStringOperation.Contains && argument is SlotExpression slot)
        {
            Mapped match = Visit(receiver, null);
            Mapped like = Parameter(slot, match.Typing with { EnumType = null }, pattern);
            return Mapped.Predicate(new SqlLike(match.Sql, like.Sql));
        }
        (Mapped x, Mapped y) = Pair(receiver, argument, static mapped => mapped.Typing);
        return Mapped.Predicate(
            new SqlStringFunction(operation, [x.Sql, y.Sql], ScalarKind.Boolean, "boolean", x.Sql.MayBeNull || y.Sql.MayBeNull)
        );
    }

    private Mapped StringFunction(SqlStringOperation operation, Expression receiver)
    {
        SqlExpression value = Visit(receiver, null).Sql;
        ScalarKind kind = operation == SqlStringOperation.Length ? ScalarKind.Int32 : ScalarKind.String;
        List<SqlExpression> arguments = [value];
        if (operation == SqlStringOperation.Trim)
            arguments.Add(WhitespaceParameter());
        return new Mapped(
            new SqlStringFunction(operation, arguments, kind, dialect.WrittenType(kind), value.MayBeNull),
            null,
            null
        );
    }

    // The module's own parameter (R2a): no slot, one placeholder however many Trim calls the query holds.
    private SqlParameter WhitespaceParameter()
    {
        var key = new ParameterKey(ParameterKey.ModuleSlot, (int)ValueTransform.None);
        string text = dialect.WrittenType(ScalarKind.String);
        Plan(
            new ParameterPlan(key, ValueTransform.None, ScalarKind.String, text, "Trim()")
            {
                ModuleValue = dialect.TrimArgument(Whitespace),
            }
        );
        return new SqlParameter(key, ScalarKind.String, text, false);
    }

    // Spec §3.6 (R17): the collection is a value sent as one array taking the item's mapping; null elements are removed
    // from it, and when there were any the item's own NULL matches.
    private Mapped CollectionContains(MethodCallExpression call)
    {
        MethodInfo method = call.Method;
        var arguments = call.Arguments;
        Expression collection;
        Expression item;
        if (method.IsStatic && method.DeclaringType == typeof(Enumerable) && arguments.Count == 2)
        {
            (collection, item) = (arguments[0], arguments[1]);
        }
        else if (
            method.IsStatic
            && method.DeclaringType == typeof(MemoryExtensions)
            && arguments.Count is 2 or 3
            && arguments[0] is SlotExpression { ValueType.IsArray: true }
        )
        {
            if (arguments.Count == 3 && !IsNullConstant(arguments[2]))
                throw Refused(call, "Contains over an array translates only with the default comparer.");
            (collection, item) = (arguments[0], arguments[1]);
        }
        else if (
            !method.IsStatic
            && call.Object is { } owner
            && arguments.Count == 1
            && method.DeclaringType is { IsGenericType: true } declaring
            && Array.IndexOf(ContainsOwners, declaring.GetGenericTypeDefinition()) >= 0
        )
        {
            (collection, item) = (owner, arguments[0]);
        }
        else
        {
            throw Refused(call, ContainsForms);
        }
        if (collection is not SlotExpression slot)
            throw Refused(call, "Contains translates only over a collection that references no lambda parameter.");

        Mapped x = Visit(item, null);
        SqlTyping typing = x.Typing;
        ValueTransform transform = EnumTransform(typing);
        var key = new ParameterKey(slot.Index, (int)transform);
        Plan(
            new ParameterPlan(key, transform, typing.Kind, typing.StoreType, QueryPrinter.Print(slot, sensitive))
            {
                IsCollection = true,
                ColumnKind = ColumnKind(typing),
                EnumType = typing.EnumType,
            }
        );
        var any = new SqlAny(x.Sql, new SqlParameter(key, typing.Kind, typing.StoreType, false));
        if (!nullElements[slot.Index])
            return Mapped.Predicate(any);
        var isNull = new SqlUnary(SqlUnaryOperator.IsNull, x.Sql, ScalarKind.Boolean, "boolean", false);
        return Mapped.Predicate(Logical(SqlOperator.Or, any, isNull) with { MayBeNull = false });
    }

    // The comparer argument C# 14 writes for an array of enums or nullables: the constant null, never a variable.
    private bool IsNullConstant(Expression node) =>
        node is SlotExpression { Template: ValuePosition } slot && nullSlots[slot.Index];

    private static ValueTransform EnumTransform(SqlTyping typing) =>
        typing.EnumType is null ? ValueTransform.None
        : typing.StoresText ? ValueTransform.EnumName
        : ValueTransform.EnumNumber;

    private DateTimeKind? ColumnKind(SqlTyping typing) =>
        typing.Kind == ScalarKind.DateTime && typing.Column is not null ? dialect.DateTimeKindOf(typing.StoreType) : null;

    private static string BuildWhitespace()
    {
        var set = new System.Text.StringBuilder();
        for (int c = char.MinValue; c <= char.MaxValue; c++)
        {
            if (char.IsWhiteSpace((char)c))
                set.Append((char)c);
        }
        return set.ToString();
    }

    // Decision 10: T.Equals(T), string.Equals(string), static string.Equals(string, string), and object.Equals(object)
    // when the argument's unconverted type is the receiver's.
    private Mapped EqualsCall(MethodCallExpression call)
    {
        MethodInfo method = call.Method;
        if (method.IsStatic)
        {
            if (
                method.DeclaringType == typeof(string)
                && call.Arguments.Count == 2
                && call.Arguments[0].Type == typeof(string)
                && call.Arguments[1].Type == typeof(string)
            )
            {
                return Compare(call, call.Arguments[0], call.Arguments[1], SqlOperator.Equal);
            }
        }
        else if (call.Object is { } receiver && call.Arguments.Count == 1)
        {
            Expression argument = call.Arguments[0];
            Type parameter = method.GetParameters()[0].ParameterType;
            if (parameter == receiver.Type)
                return Compare(call, receiver, argument, SqlOperator.Equal);
            if (parameter == typeof(object) && Unconverted(argument, receiver.Type) is { } same)
                return Compare(call, receiver, same, SqlOperator.Equal);
        }
        throw Refused(
            call,
            "only T.Equals(T), string.Equals(string, string) and object.Equals(object) with an argument of the receiver's type translate."
        );
    }

    // Convert(x, object) is transparent only as the argument of object.Equals(object), and only when x has the receiver's
    // type; a value converted outside the lambda is one slot whose template shows the conversion.
    private static Expression? Unconverted(Expression argument, Type receiver) =>
        argument switch
        {
            UnaryExpression { NodeType: ExpressionType.Convert } convert
                when convert.Type == typeof(object) && convert.Operand.Type == receiver => convert.Operand,
            SlotExpression { Template: UnaryExpression { NodeType: ExpressionType.Convert } convert } slot
                when convert.Type == typeof(object) && convert.Operand.Type == receiver => slot,
            _ => null,
        };

    // C# compares an enum through its underlying integer (Convert(p.Level, Int32) == 3); the comparison reads the
    // enum's own mapping instead, so a value is written as the column stores it.
    private static Expression StripEnum(Expression node)
    {
        if (node is not UnaryExpression { NodeType: ExpressionType.Convert, Method: null } convert)
            return node;
        Type operand = Nullable.GetUnderlyingType(convert.Operand.Type) ?? convert.Operand.Type;
        Type target = Nullable.GetUnderlyingType(convert.Type) ?? convert.Type;
        return operand.IsEnum && target == operand.GetEnumUnderlyingType() ? convert.Operand : node;
    }

    // A widened column compared within one operator family is compared uncast: the cross-type operator compares exactly
    // and an index on the column stays usable (spec §3.6).
    private SqlExpression Unwidened(SqlExpression operand) =>
        operand is SqlCast { Operand: SqlColumnRef column } cast
        && column.StoreType == dialect.WrittenType(column.Kind)
        && Family(column.Kind) is { } family
        && Family(cast.Kind) == family
            ? column
            : operand;

    private static int? Family(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Int16 or ScalarKind.Int32 or ScalarKind.Int64 => 0,
            ScalarKind.Single or ScalarKind.Double => 1,
            _ => null,
        };

    private ScalarKind NumericKind(Expression node) =>
        ScalarTypes.TryClassify(node.Type, out ScalarType type)
        && type.EnumType is null
        && type.Kind
            is ScalarKind.Int16
                or ScalarKind.Int32
                or ScalarKind.Int64
                or ScalarKind.Single
                or ScalarKind.Double
                or ScalarKind.Decimal
            ? type.Kind
            : throw Refused(node, Untranslatable);

    // C#'s implicit numeric conversions between the kinds a column maps.
    private static bool Widens(Type from, Type to)
    {
        if (from == typeof(short))
            return to == typeof(int) || to == typeof(long) || IsReal(to);
        if (from == typeof(int))
            return to == typeof(long) || IsReal(to);
        if (from == typeof(long))
            return IsReal(to);
        return from == typeof(float) && to == typeof(double);

        static bool IsReal(Type type) => type == typeof(float) || type == typeof(double) || type == typeof(decimal);
    }

    private static ScalarKind KindOf(Type type) =>
        ScalarTypes.TryClassify(type, out ScalarType scalar) ? scalar.Kind : throw new ArgumentOutOfRangeException(nameof(type));

    private bool IsNullSlot(Expression node) => node is SlotExpression slot && nullSlots[slot.Index];

    /// <summary>Whether <paramref name="slot"/> holds null in the query being translated.</summary>
    /// <param name="slot">A value slot of the query.</param>
    /// <returns>Its bit of the null pattern.</returns>
    public bool IsNull(SlotExpression slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return nullSlots[slot.Index];
    }

    private NotSupportedException Refused(Expression node, string reason) => QueryTranslator.Refused(node, reason, sensitive);

    /// <summary>A two-valued AND or OR of two predicates.</summary>
    /// <param name="op">AND or OR.</param>
    /// <param name="left">The left predicate.</param>
    /// <param name="right">The right predicate.</param>
    /// <returns>The node.</returns>
    public static SqlBinary Logical(SqlOperator op, SqlExpression left, SqlExpression right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new SqlBinary(op, left, right, ScalarKind.Boolean, "boolean", left.MayBeNull || right.MayBeNull);
    }

    /// <summary>The negation of a predicate.</summary>
    /// <param name="operand">The predicate.</param>
    /// <returns>The node.</returns>
    public static SqlUnary Not(SqlExpression operand)
    {
        ArgumentNullException.ThrowIfNull(operand);
        return new SqlUnary(SqlUnaryOperator.Not, operand, ScalarKind.Boolean, "boolean", operand.MayBeNull);
    }
}
