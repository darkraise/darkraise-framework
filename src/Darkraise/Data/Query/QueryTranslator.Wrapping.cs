using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private sealed partial class Translation
    {
        // The select built so far becomes a derived table read by a new, empty select. Its orderings stay inside when
        // it pages, and are repeated outside when keepOrderings says so; one not in the inner list becomes a hidden
        // column the outer select list does not read (R3).
        private SqlColumnRef[] Wrap(bool keepOrderings, bool numbered = false, IReadOnlyList<SqlExpression>? extra = null)
        {
            SqlExpression[] items = Expressions(element);
            string alias = "t" + ++aliases;
            List<SqlProjection> projection = [];
            Dictionary<SqlExpression, SqlColumnRef> columns = [];
            SqlColumnRef Column(SqlExpression expression)
            {
                string name = "c" + projection.Count;
                projection.Add(new SqlProjection(expression, name));
                var column = new SqlColumnRef(alias, name, expression.Kind, expression.StoreType, expression.MayBeNull)
                {
                    Collation = (expression as SqlColumnRef)?.Collation,
                };
                columns.TryAdd(expression, column);
                return column;
            }

            SqlExpression[] mapped = [.. items.Select(Column)];
            SqlColumnRef[] added = [.. (extra ?? []).Select(Column)];
            List<SqlOrdering> outer = [];
            if (keepOrderings)
            {
                foreach (SqlOrdering ordering in orderings)
                {
                    SqlColumnRef column = columns.TryGetValue(ordering.Expression, out SqlColumnRef? known)
                        ? known
                        : Column(ordering.Expression);
                    outer.Add(new SqlOrdering(column, ordering.Descending));
                }
            }

            // Numbered rows tell apart the occurrences of an entity the joins repeat: each is one result of its own.
            if (numbered)
            {
                occurrence = Column(new SqlRowNumber([], [.. orderings]));
                outer.Add(new SqlOrdering(occurrence, Descending: false));
            }
            var inner = new SelectExpression(source, predicate, Paged ? orderings : [], limit, offset, distinct, projection)
            {
                GroupBy = groupBy,
                Having = having,
            };
            source = new SqlDerivedSource(inner, alias);
            joins = [];
            predicate = null;
            groupBy = [];
            having = null;
            orderings = outer;
            limit = null;
            offset = null;
            distinct = false;
            int next = 0;
            element = Remap(element, mapped, ref next);
            return added;
        }

        // A database that binds each placeholder alone cannot tell GROUP BY x / ? from the select list's x / ? (MySQL
        // 1055): a key holding a parameter is computed once, as a column of a derived table, and grouped by that column.
        private Element WrapKey(Element key)
        {
            SqlColumnRef[] columns = Wrap(keepOrderings: false, extra: Expressions(key));
            int next = 0;
            return Remap(key, columns, ref next);
        }

        // Whether the database takes the key as a GROUP BY expression: it may need one that reads a column of the select's
        // own sources, and no subquery.
        private bool Groups(SqlExpression key) =>
            dialect.PlaceholderMode == SqlPlaceholderMode.PerOccurrence ? !HoldsParameter(key)
            : dialect.GroupsPlainColumnsOnly
                ? !SqlNodes.HoldsSubquery(key)
                    && SqlNodes.Holds(key, part => part is SqlColumnRef column && source.Declares(column.Table))
            : true;

        // An aggregate's argument holding a subquery, where the database refuses one: the argument is computed for each row
        // by a joined derived table, and the aggregate reads its column.
        private SqlExpression? Argument(SqlExpression? argument)
        {
            if (argument is null || !dialect.GroupsPlainColumnsOnly || !SqlNodes.HoldsSubquery(argument))
                return argument;
            string alias = "t" + ++aliases;
            var computed = new SelectExpression(null, null, [], null, null, false, [new SqlProjection(argument, "c0")]);
            source = new SqlJoinSource(source, new SqlDerivedSource(computed, alias), SqlJoinKind.CrossApply, null);
            return new SqlColumnRef(alias, "c0", argument.Kind, argument.StoreType, argument.MayBeNull);
        }

        private static bool HoldsParameter(SqlExpression expression) =>
            expression switch
            {
                SqlParameter => true,
                SqlBinary binary => HoldsParameter(binary.Left) || HoldsParameter(binary.Right),
                SqlUnary unary => HoldsParameter(unary.Operand),
                SqlCast cast => HoldsParameter(cast.Operand),
                SqlCoalesce coalesce => coalesce.Arguments.Any(HoldsParameter),
                SqlCase sqlCase => sqlCase.Branches.Any(b => HoldsParameter(b.When) || HoldsParameter(b.Then))
                    || HoldsParameter(sqlCase.Else),
                SqlStringFunction function => function.Arguments.Any(HoldsParameter),
                SqlLike like => HoldsParameter(like.Match) || HoldsParameter(like.Pattern),
                SqlDatePart part => HoldsParameter(part.Operand),
                SqlDateTruncate truncate => HoldsParameter(truncate.Operand),
                SqlAtUtc utc => HoldsParameter(utc.Operand),
                _ => false,
            };

        // The element read back from a derived table's columns, which are its expressions in flattening order.
        private static Element Remap(Element element, SqlExpression[] columns, ref int next)
        {
            switch (element)
            {
                case EntityElement entity:
                    SqlExpression[] own = columns[next..(next + entity.Columns.Length)];
                    next += own.Length;
                    return entity with { Columns = own };
                case ScalarElement scalar:
                    return scalar with { Value = scalar.Value with { Sql = columns[next++] } };
                case NewElement creation:
                    var arguments = new Element[creation.Arguments.Length];
                    for (int i = 0; i < arguments.Length; i++)
                        arguments[i] = Remap(creation.Arguments[i], columns, ref next);
                    var bindings = new (PropertyInfo, Element)[creation.Bindings.Length];
                    for (int i = 0; i < bindings.Length; i++)
                        bindings[i] = (creation.Bindings[i].Property, Remap(creation.Bindings[i].Value, columns, ref next));
                    return creation with { Arguments = arguments, Bindings = bindings };
                case GroupElement group:
                    SqlExpression[] key = columns[next..(next + group.OuterKey.Length)];
                    next += key.Length;
                    return group with { OuterKey = key };
                case CollectionElement collection:
                    // Typed Element: returned directly, CA1859 asks Remap to return CollectionElement.
                    Element carried = RemapCarried(collection, columns, ref next);
                    return carried;
                default:
                    throw new UnreachableException();
            }
        }

        private TranslatedQuery Result()
        {
            if (Carries(element))
                return CarriedResult();
            if (SplitQuery && element is EntityElement { Includes: { } split } entities && Collects(split))
                return SplitResult(entities, split);
            // A root that pages or is distinct is a derived table before its collections join, so the page counts roots.
            // A root the joins before it can repeat (a navigation's principal, a SelectMany, a Join) also numbers its
            // rows there, so that its collection rows group per occurrence rather than per key.
            bool collects = element is EntityElement { Includes: { } tree } && Collects(tree);
            bool repeats = collects && !distinct && RepeatsRoots(source);
            if (collects && (Paged || distinct || repeats))
                Wrap(keepOrderings: true, numbered: repeats);
            List<SqlOrdering> keys = [];
            element = Included(element, keys, top: true);
            if (keys.Count > 0)
                orderings = Merged(orderings, keys);
            SqlExpression[] items = Expressions(element);
            int next = 0;
            ProjectionPlan plan = Plan(element, ref next);
            if (occurrence is not null)
            {
                plan = ((EntityProjection)plan) with { Occurrence = items.Length };
                items = [.. items, occurrence];
            }
            return Done(Current([.. items.Select(item => new SqlProjection(item, null))]), plan);
        }

        // Whether a source can hold one root more than once: a join, UNION ALL, or a derived table over either that is
        // not distinct.
        private static bool RepeatsRoots(SqlSource? source) =>
            source switch
            {
                SqlJoinSource => true,
                SqlSetSource set => set.Kind == SqlSetKind.UnionAll,
                SqlDerivedSource derived => !derived.Select.Distinct && RepeatsRoots(derived.Select.Source),
                _ => false,
            };

        // Orderings followed by keys, less any key the orderings already sort by.
        private static List<SqlOrdering> Merged(List<SqlOrdering> orderings, List<SqlOrdering> keys) =>
            [.. orderings, .. keys.Where(key => !orderings.Any(ordering => ordering.Expression.Equals(key.Expression)))];

        private readonly record struct State(
            SqlSource Source,
            SqlExpression? Predicate,
            List<SqlOrdering> Orderings,
            SqlExpression? Limit,
            SqlExpression? Offset,
            bool Distinct,
            List<SqlExpression> GroupBy,
            SqlExpression? Having,
            Element Element,
            Dictionary<(SqlExpression[] Owner, RuntimeNavigation Navigation), EntityElement> Joins,
            int Aliases
        );

        private State Save() =>
            new(source, predicate, [.. orderings], limit, offset, distinct, [.. groupBy], having, element, new(joins), aliases);

        private void Restore(State state)
        {
            source = state.Source;
            predicate = state.Predicate;
            orderings = [.. state.Orderings];
            limit = state.Limit;
            offset = state.Offset;
            distinct = state.Distinct;
            groupBy = [.. state.GroupBy];
            having = state.Having;
            element = state.Element;
            joins = new(state.Joins);
            aliases = state.Aliases;
        }

        private TranslatedQuery Limited(TerminalOperator terminal, SqlLiteralKind rows)
        {
            if (terminal is TerminalOperator.First or TerminalOperator.FirstOrDefault && predicate is null)
                Warn(terminal.ToString());
            if (limit is not null)
                Wrap(keepOrderings: true);
            limit = new SqlLiteral(rows);
            return Result();
        }

        // Any and All test whether a row exists; neither needs the select's orderings. All's predicate is already in
        // the select when tested says so.
        private TranslatedQuery Test(LambdaExpression? all, bool tested)
        {
            Unordered();
            if (all is not null && !tested)
                predicate = And(predicate, ExpressionTranslator.Not(Predicate(all)));
            SqlExpression exists = new SqlExists(Current([new SqlProjection(new SqlLiteral(SqlLiteralKind.One), null)]));
            if (all is not null)
                exists = ExpressionTranslator.Not(exists);
            var select = new SelectExpression(null, null, [], null, null, false, [new SqlProjection(exists, null)]);
            string name = all is null ? nameof(Queryable.Any) : nameof(Queryable.All);
            return Done(select, new ScalarProjection(ScalarKind.Boolean, 0, typeof(bool), name));
        }

        private TranslatedQuery Aggregate(Expression tree, TerminalOperator terminal)
        {
            Unordered();
            string name = terminal.ToString();
            SqlAggregate aggregate;
            Type result;
            if (terminal is TerminalOperator.Count or TerminalOperator.LongCount)
            {
                aggregate = new SqlAggregate(
                    SqlAggregateKind.Count,
                    null,
                    ScalarKind.Int64,
                    dialect.WrittenType(ScalarKind.Int64),
                    false
                );
                result = terminal == TerminalOperator.Count ? typeof(int) : typeof(long);
            }
            else
            {
                if (element is not ScalarElement scalar)
                    throw Refused(tree, name + " needs a scalar: select one first.");
                aggregate = Aggregated(terminal, scalar, tree, out result);
            }

            SelectExpression select = Current([new SqlProjection(aggregate, null)]);
            return Done(select, new ScalarProjection(aggregate.Kind, 0, result, name));
        }

        // The aggregate of a scalar terminal, or of a group read (spec §3.4), typed as C# types it: SUM in its operand's
        // kind, AVG of an integer in double, MIN and MAX in the operand's store type.
        private SqlAggregate Aggregated(TerminalOperator terminal, ScalarElement scalar, Expression node, out Type result)
        {
            string name = terminal.ToString();
            if (terminal is TerminalOperator.Min or TerminalOperator.Max && scalar.Value.EnumType is not null)
                throw Refused(node, name + " of an enum is not supported.");
            SqlExpression operand = Argument(scalar.Value.Sql)!;
            result = scalar.ClrType;
            switch (terminal)
            {
                case TerminalOperator.Sum:
                    return new SqlAggregate(
                        SqlAggregateKind.Sum,
                        operand,
                        operand.Kind,
                        dialect.WrittenType(operand.Kind),
                        false
                    );
                case TerminalOperator.Average:
                    Type underlying = Nullable.GetUnderlyingType(result) ?? result;
                    bool integer = underlying == typeof(int) || underlying == typeof(long);
                    ScalarKind kind = integer ? ScalarKind.Double : operand.Kind;
                    if (integer)
                        result = underlying == result ? typeof(double) : typeof(double?);
                    return new SqlAggregate(SqlAggregateKind.Average, operand, kind, dialect.WrittenType(kind), true);
                default:
                    SqlAggregateKind extreme = terminal == TerminalOperator.Min ? SqlAggregateKind.Min : SqlAggregateKind.Max;
                    return new SqlAggregate(extreme, operand, operand.Kind, operand.StoreType, true);
            }
        }

        // An aggregate or test removes the select's orderings and drops the carried collections; a paged or distinct
        // select keeps its own orderings inside a derived table (R4), and a grouped select is one so that the terminal
        // reads its groups.
        private void Unordered()
        {
            element = Uncarried(element);
            if (Paged || distinct || Grouped)
                Wrap(keepOrderings: false);
            else
                orderings = [];
        }

        private SelectExpression Current(IReadOnlyList<SqlProjection> projection) =>
            new(source, predicate, orderings, limit, offset, distinct, projection) { GroupBy = [.. groupBy], Having = having };

        private TranslatedQuery Done(SelectExpression select, ProjectionPlan projection) =>
            new(NullSemantics.Rewrite(select), projection, [.. expressions.Plans], pagingWarning, composed)
            {
                IncludeWarning = includeWarning,
                CollectionWarning = collectionWarning,
                Untracked = untracked,
            };
    }
}
