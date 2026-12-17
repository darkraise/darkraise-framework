using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string IncludeBeforeSet = "Include applies after the set operation.";

    private sealed partial class Translation
    {
        // Union, Concat, Intersect or Except (spec §3.5): the select built so far and a nested translation of the second
        // argument become the two operands of a set source, read by a new, empty select. Each operand keeps its orderings
        // only when it pages; the parts of the two elements pair up in the first one's order.
        private void SetOperation(MethodCallExpression call)
        {
            string name = call.Method.Name;
            if (call.Arguments.Count != 2)
                throw Overload(call);
            if ((IncludeIn(call.Arguments[0]) ?? IncludeIn(call.Arguments[1])) is { } include)
                throw Refused(include, IncludeBeforeSet);
            if (Carries(element))
                throw Refused(call.Arguments[0], CarriedOperand);

            Translation right =
                Sequence(call.Arguments[1], null, operand: true)
                ?? throw Refused(call.Arguments[1], $"the second operand of {name} must be a query of this context.");
            aliases = right.aliases;
            pagingWarning ??= right.pagingWarning;
            untracked |= right.untracked;
            if (right.element is GroupingElement grouping)
                throw Refused(grouping.Source, GroupNeedsSelect);
            if (Carries(right.element))
                throw Refused(call.Arguments[1], CarriedOperand);

            List<SqlExpression> lefts = [];
            List<SqlExpression> rights = [];
            Pair(call, element, right.element, lefts, rights);

            string alias = "t" + ++aliases;
            var leftItems = new SqlProjection[lefts.Count];
            var rightItems = new SqlProjection[rights.Count];
            var columns = new SqlExpression[lefts.Count];
            for (int i = 0; i < columns.Length; i++)
            {
                SqlExpression left = lefts[i];
                SqlExpression other = rights[i];
                if (left.StoreType != other.StoreType)
                {
                    string written = dialect.WrittenType(left.Kind);
                    left = new SqlCast(left, written, left.Kind);
                    other = new SqlCast(other, written, other.Kind);
                }
                string column = "c" + i;
                leftItems[i] = new SqlProjection(left, column);
                rightItems[i] = new SqlProjection(other, column);
                columns[i] = new SqlColumnRef(alias, column, left.Kind, left.StoreType, left.MayBeNull || other.MayBeNull)
                {
                    Collation =
                        left is SqlColumnRef first && other is SqlColumnRef second && first.Collation == second.Collation
                            ? first.Collation
                            : null,
                };
            }

            SqlSetKind kind = name switch
            {
                nameof(Queryable.Union) => SqlSetKind.Union,
                nameof(Queryable.Concat) => SqlSetKind.UnionAll,
                nameof(Queryable.Intersect) => SqlSetKind.Intersect,
                _ => SqlSetKind.Except,
            };
            source = new SqlSetSource(OperandSelect(leftItems), right.OperandSelect(rightItems), kind, alias);
            joins = [];
            predicate = null;
            groupBy = [];
            having = null;
            orderings = [];
            limit = null;
            offset = null;
            distinct = false;
            int next = 0;
            element = Remap(element, columns, ref next);
        }

        // An operand of a set operation: its filter, grouping, distinctness and paging, and its orderings when it pages.
        private SelectExpression OperandSelect(IReadOnlyList<SqlProjection> projection) =>
            new(source, predicate, Paged ? orderings : [], limit, offset, distinct, projection)
            {
                GroupBy = [.. groupBy],
                Having = having,
            };

        // The two operands' parts, paired: entities of one type column by column, scalars of one kind and enum mapping,
        // objects of one constructor argument by argument and member by member.
        private void Pair(
            MethodCallExpression call,
            Element left,
            Element right,
            List<SqlExpression> lefts,
            List<SqlExpression> rights
        )
        {
            switch ((left, right))
            {
                case (EntityElement first, EntityElement second) when ReferenceEquals(first.Type, second.Type):
                    lefts.AddRange(first.Columns);
                    rights.AddRange(second.Columns);
                    return;
                case (ScalarElement first, ScalarElement second)
                    when first.Value.Sql.Kind == second.Value.Sql.Kind && first.Value.EnumType == second.Value.EnumType:
                    lefts.Add(first.Value.Sql);
                    rights.Add(second.Value.Sql);
                    return;
                case (NewElement first, NewElement second)
                    when first.Constructor == second.Constructor && first.Bindings.Length == second.Bindings.Length:
                    for (int i = 0; i < first.Arguments.Length; i++)
                        Pair(call, first.Arguments[i], second.Arguments[i], lefts, rights);
                    foreach ((PropertyInfo property, Element value) in first.Bindings)
                    {
                        Element matched =
                            Bound(second, property)
                            ?? throw Refused(
                                call,
                                $"the operands of {call.Method.Name} differ: {first.Source} sets {property.Name}, {second.Source} does not."
                            );
                        Pair(call, value, matched, lefts, rights);
                    }
                    return;
            }
            throw Refused(call, $"the operands of {call.Method.Name} differ: {Describe(left)} and {Describe(right)}.");
        }

        private static Element? Bound(NewElement creation, PropertyInfo property)
        {
            foreach ((PropertyInfo bound, Element value) in creation.Bindings)
            {
                if (bound.Name == property.Name && bound.DeclaringType == property.DeclaringType)
                    return value;
            }
            return null;
        }

        private static string Describe(Element element) =>
            element switch
            {
                EntityElement entity => "an entity " + entity.Type.DisplayName,
                ScalarElement scalar => scalar.Source + " (" + scalar.Value.Sql.StoreType + ")",
                NewElement creation => creation.Source,
                _ => "a sequence",
            };

        // The first Include or ThenInclude written on an operand, which the set operation does not carry.
        private static MethodCallExpression? IncludeIn(Expression operand)
        {
            Expression at = operand;
            while (true)
            {
                switch (at)
                {
                    case MethodCallExpression call when IncludeTree.IsInclude(call):
                        return call;
                    case MethodCallExpression { Arguments.Count: > 0 } call:
                        at = call.Arguments[0];
                        break;
                    case UnaryExpression cast:
                        at = cast.Operand;
                        break;
                    default:
                        return null;
                }
            }
        }
    }
}
