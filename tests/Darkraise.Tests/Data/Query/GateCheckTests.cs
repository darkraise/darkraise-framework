using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Xunit;

namespace Darkraise.Tests.Data.Query;

/// <summary>A golden case whose query translates to SQL text: the tree it builds over a context and its terminal.</summary>
internal sealed record GoldenQuery(Func<QueryShop, Expression> Tree, TerminalOperator Terminal);

// Data gates register row 9 (spec §3.11, A5): over every golden case that produces text, each value of the query is
// replaced by a sentinel no SQL could contain; the text must hold no sentinel, no literal but §3.10's, and no
// identifier but the model's tables and columns and the module's aliases.
public sealed partial class GateCheckTests
{
    private static readonly Dictionary<string, GoldenQuery> Cases = new(
        OperatorGoldenTests
            .GateQueries.Concat(ExpressionGoldenTests.GateQueries)
            .Concat(StringCollectionGoldenTests.GateQueries)
            .Concat(NullSemanticsGoldenTests.GateQueries)
            .Concat(ProjectionGoldenTests.GateQueries)
    );

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    [Fact]
    public void Every_golden_family_is_enumerated()
    {
        string[] families = [.. Cases.Keys.Select(name => name[..name.IndexOf('/', StringComparison.Ordinal)]).Distinct()];

        Assert.Equal(
            [
                "Collections",
                "Conversions",
                "Derivations",
                "Enums",
                "Extras",
                "Forms",
                "Operators",
                "Orderings",
                "Rewrites",
                "Selects",
                "Strings",
                "Wrapping",
            ],
            families.Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Every_value_is_a_parameter(string name)
    {
        GoldenQuery golden = Cases[name];
        using QueryShop shop = QueryShop.Offline();
        Expression tree = golden.Tree(shop);

        Substitution substitution = Substitute(tree, golden.Terminal, namedEnums: false);
        (string sql, IReadOnlyList<object?> values) translated;
        try
        {
            translated = shop.QueryProvider.TranslateForTest(substitution.Tree, golden.Terminal);
        }
        catch (InvalidOperationException refused) when (refused.Message.Contains("has no member name", StringComparison.Ordinal))
        {
            // An enum stored by name refuses a value with no member name: the text enum's sentinel is a named member.
            substitution = Substitute(tree, golden.Terminal, namedEnums: true);
            translated = shop.QueryProvider.TranslateForTest(substitution.Tree, golden.Terminal);
        }
        string sql = translated.sql;

        foreach (string sentinel in substitution.Sentinels)
            Assert.False(sql.Contains(sentinel, StringComparison.Ordinal), $"{name}: the text holds the value {sentinel}: {sql}");
        Assert.True(
            translated.values.Count(value => value is bool) >= substitution.Booleans,
            $"{name}: a bool value is not a placeholder: {sql}"
        );

        string unquoted = QuotedIdentifier().Replace(sql, " ");
        foreach (Match literal in StringLiteral().Matches(unquoted))
            Assert.True(literal.Value == "''", $"{name}: the text holds the string literal {literal.Value}: {sql}");
        foreach (Match number in NumberLiteral().Matches(StringLiteral().Replace(unquoted, " ")))
            Assert.True(number.Value is "0" or "1" or "2", $"{name}: the text holds the number {number.Value}: {sql}");

        HashSet<string> known = Identifiers(shop);
        foreach (Match identifier in QuotedIdentifier().Matches(sql))
        {
            string inner = identifier.Groups["name"].Value;
            Assert.True(
                known.Contains(inner) || ModuleAlias().IsMatch(inner),
                $"{name}: the text quotes {identifier.Value}, which is no model table, column or alias: {sql}"
            );
        }
    }

    private static HashSet<string> Identifiers(QueryShop shop)
    {
        HashSet<string> names = [];
        foreach (Type type in (Type[])[typeof(Patron), typeof(Visit)])
        {
            RuntimeEntityType entity = shop.GetModel().FindEntityType(type)!;
            names.Add(entity.Table);
            foreach (RuntimeProperty property in entity.Properties)
                names.Add(property.Column);
        }
        return names;
    }

    private static Substitution Substitute(Expression tree, TerminalOperator terminal, bool namedEnums)
    {
        ShapeKey key = ShapeKey.Capture(tree, terminal);
        Assert.True(key.TryMatch(tree, terminal, out object?[] values));
        var substitution = new Substitution(namedEnums);
        var replacements = new Dictionary<Expression, Expression>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(tree);
        Assert.Equal(values.Length, slots.Count);
        foreach (ValueSlot slot in slots)
        {
            object? value = values[slot.Index];
            if (value is null)
                continue;
            Type type = slot.Type;
            // C# compares an enum through its integer: the sentinel is the operand's, an enum.
            if (
                slot.Subtree is UnaryExpression { NodeType: ExpressionType.Convert } widened
                && (Nullable.GetUnderlyingType(widened.Operand.Type) ?? widened.Operand.Type) is { IsEnum: true } enumType
                && value is not Enum
            )
            {
                value = Enum.ToObject(enumType, value);
                type = widened.Operand.Type;
            }
            // C# folds an enum member into an integer constant; under named enums it may be one only a name can write,
            // so it stays (its golden test pins its placeholder).
            if (namedEnums && slot.Subtree is ConstantExpression && value is int)
                continue;
            object? sentinel = substitution.For(type, value);
            if (ReferenceEquals(sentinel, value))
                continue;
            replacements[slot.Subtree] = slot.Subtree switch
            {
                _ when ParameterEvaluator.SpanOperand(slot.Subtree) is { } operand => ((MethodCallExpression)slot.Subtree).Update(
                    null,
                    [Expression.Constant(sentinel, operand.Type)]
                ),
                // A boxing conversion keeps its operand's type, which the translator reads.
                UnaryExpression { NodeType: ExpressionType.Convert } convert
                    when convert.Operand.Type.IsInstanceOfType(sentinel) => convert.Update(
                    Expression.Constant(sentinel, convert.Operand.Type)
                ),
                _ => Expression.Constant(sentinel, slot.Subtree.Type),
            };
        }
        substitution.Tree = new Replacer(replacements).Visit(tree)!;
        return substitution;
    }

    [GeneratedRegex("\"(?<name>[^\"]*)\"")]
    private static partial Regex QuotedIdentifier();

    [GeneratedRegex("'(?:[^']|'')*'")]
    private static partial Regex StringLiteral();

    // A number not part of a word or a placeholder ($1).
    [GeneratedRegex(@"(?<![\w$.])\d+(?:\.\d+)?(?![\w.])")]
    private static partial Regex NumberLiteral();

    [GeneratedRegex("^[tc][0-9]+$")]
    private static partial Regex ModuleAlias();

    private sealed class Replacer(Dictionary<Expression, Expression> replacements) : ExpressionVisitor
    {
        public override Expression? Visit(Expression? node) =>
            node is not null && replacements.TryGetValue(node, out Expression? replacement) ? replacement : base.Visit(node);
    }

    // The sentinels of one case, numbered in slot order, and the strings the text must not hold.
    private sealed class Substitution(bool namedEnums)
    {
        private int next;

        public Expression Tree { get; set; } = Expression.Empty();

        public List<string> Sentinels { get; } = [];

        public int Booleans { get; private set; }

        public object? For(Type type, object value)
        {
            if (value is bool)
            {
                Booleans++;
                return value;
            }
            if (value is not string && value is IEnumerable elements)
                return Collection(type, elements);
            return Scalar(Nullable.GetUnderlyingType(type) ?? type, value);
        }

        private object Collection(Type type, IEnumerable elements)
        {
            Type element = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
            object?[] items = [.. elements.Cast<object?>().Select(item => item is null ? null : For(element, item))];
            Array array = Array.CreateInstance(element, items.Length);
            for (int i = 0; i < items.Length; i++)
                array.SetValue(items[i], i);
            if (type.IsAssignableFrom(array.GetType()))
                return array;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
            {
                MethodInfo create = typeof(ImmutableArray)
                    .GetMethods()
                    .Single(method =>
                        method.Name == nameof(ImmutableArray.CreateRange)
                        && method.GetParameters() is [{ ParameterType: { IsGenericType: true } sequence }]
                        && sequence.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                    )
                    .MakeGenericMethod(element);
                return create.Invoke(null, [array])!;
            }
            return Activator.CreateInstance(type, array)!;
        }

        private object Scalar(Type type, object value)
        {
            int n = next++;
            object sentinel;
            string text;
            switch (value)
            {
                case string:
                    sentinel = text = $"Z9q-{n}";
                    break;
                case int:
                    sentinel = 7_777_001 + n;
                    text = sentinel.ToString()!;
                    break;
                case long:
                    sentinel = 7_777_001L + n;
                    text = sentinel.ToString()!;
                    break;
                case short:
                    sentinel = (short)(7_001 + n);
                    text = sentinel.ToString()!;
                    break;
                case decimal:
                    sentinel = 7777.5m + n;
                    text = ((decimal)sentinel).ToString(CultureInfo.InvariantCulture);
                    break;
                case double:
                    sentinel = 7777.5 + n;
                    text = ((double)sentinel).ToString(CultureInfo.InvariantCulture);
                    break;
                case float:
                    sentinel = 7777.5f + n;
                    text = ((float)sentinel).ToString(CultureInfo.InvariantCulture);
                    break;
                case Guid:
                    sentinel = Guid.Parse($"7a7a0000-0000-0000-0000-{n:D12}");
                    text = sentinel.ToString()!;
                    break;
                case DateTime original:
                    sentinel = DateTime.SpecifyKind(new DateTime(2099, 7, 7).AddDays(n), original.Kind);
                    text = "2099";
                    break;
                case Enum when namedEnums:
                    Array members = Enum.GetValuesAsUnderlyingType(value.GetType());
                    sentinel = Enum.ToObject(value.GetType(), members.GetValue(members.Length - 1)!);
                    text = Enum.GetName(value.GetType(), sentinel)!;
                    break;
                case Enum:
                    sentinel = Enum.ToObject(value.GetType(), 70 + n);
                    text = (70 + n).ToString(CultureInfo.InvariantCulture);
                    break;
                default:
                    throw new InvalidOperationException($"No sentinel for a value of type {type.Name}.");
            }
            Sentinels.Add(text);
            return sentinel;
        }
    }
}
