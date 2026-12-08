using System.Diagnostics;
using System.Linq.Expressions;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string BulkTarget = "a bulk statement changes entities of the model that are mapped to a table.";

    private const string SetTarget =
        "a set property is a mapped scalar property of the element, written e => e.Property or e => EF.Property<T>(e, name).";

    private const string KeyedNotTranslated = "This source needs a keyed bulk statement, which is not translated.";

    // The keyed form's aliases. No alias of a source is either: the translator allocates only t<n>, c<n> and rn.
    private const string KeyedTarget = "u";
    private const string KeyedSource = "s";

    // Spec §3.2 "Classification": direct changes the source's own table under the source's predicate; keyed changes the
    // rows whose key the source, read as a derived table, returns.
    private enum BulkForm
    {
        Direct,
        Keyed,
    }

    private sealed partial class Translation
    {
        // A bulk update's tree is the source inside one marker call per SetProperty, the last call outermost. The source
        // is translated as a query; the statement is then written over the select it left.
        private TranslatedQuery Bulk(Expression tree, TerminalOperator terminal)
        {
            List<MethodCallExpression> markers = [];
            Expression query = tree;
            while (query is MethodCallExpression marker && marker.Method.DeclaringType == typeof(BulkMarkers))
            {
                markers.Add(marker);
                query = marker.Arguments[0];
            }
            markers.Reverse();

            Apply(query);
            composed = true;
            if (element is not EntityElement { Type.HasTable: true } target)
                throw Refused(query, BulkTarget);
            // An ordering that pages nothing orders no set of rows.
            if (!Paged)
                orderings = [];

            List<SqlSetter> setters = [];
            foreach (MethodCallExpression marker in markers)
                setters.Add(Setter(marker, target));

            BulkForm form = Classify();
            string? own = form == BulkForm.Keyed ? OwnTable(target) : null;
            if (form == BulkForm.Keyed && (own is null || terminal == TerminalOperator.ExecuteDelete))
                throw new NotSupportedException(KeyedNotTranslated);

            // The set values travel as the select's list, so that they and the predicate take C#'s null semantics as a
            // query's do.
            SqlProjection[] values = [.. setters.Select(setter => new SqlProjection(setter.Value, null))];
            TranslatedQuery translated = Done(
                Current(values.Length == 0 ? [new SqlProjection(new SqlLiteral(SqlLiteralKind.One), null)] : values),
                BulkResult.Instance
            );
            SelectExpression select = translated.Select;
            for (int i = 0; i < setters.Count; i++)
                setters[i] = setters[i] with { Value = select.Projection[i].Expression };
            if (own is not null)
                return translated with { Update = KeyedUpdate(target, own, select, setters) };

            var table = (SqlTableSource)source;
            if (terminal == TerminalOperator.ExecuteDelete)
                return translated with
                {
                    Delete = new DeleteExpression(table.Table, table.Alias) { Predicate = select.Predicate },
                };
            return translated with
            {
                Update = new UpdateExpression(table.Table, table.Alias, setters) { Predicate = select.Predicate },
            };
        }

        // Direct: the select is the target's table alone and its predicate. A join (a reference navigation read by the
        // source or by a set value), a derived table, a raw SQL root, a set operation, paging or Distinct is keyed.
        private BulkForm Classify() =>
            source is SqlTableSource table
            && element is EntityElement target
            && !Paged
            && !distinct
            && !Grouped
            && table.Table == TableOf(target.Type)
            && target.Columns.All(column => column is SqlColumnRef own && own.Table == table.Alias)
                ? BulkForm.Direct
                : BulkForm.Keyed;

        // The alias of the table that holds the element's own row, when the select joins it: every column of the element
        // is then that table's column of the same name, so the target's row under another alias holds the same values.
        // Null for a select that pages, is distinct or is grouped, for an element read from a derived table, a raw SQL
        // text or a set operation, and for a keyless type.
        private string? OwnTable(EntityElement target)
        {
            if (Paged || distinct || Grouped || target.Type.Key is null)
                return null;
            if (target.Columns is not [SqlColumnRef first, ..] || TableAliased(source, first.Table) is not { } table)
                return null;
            if (table.Table != TableOf(target.Type))
                return null;
            for (int i = 0; i < target.Columns.Length; i++)
            {
                bool own =
                    target.Columns[i] is SqlColumnRef column
                    && column.Table == table.Alias
                    && column.Name == target.Type.Properties[i].Column;
                if (!own)
                    return null;
            }
            return table.Alias;
        }

        // The table a select's joins read under an alias; a derived table's own sources are not the select's.
        private static SqlTableSource? TableAliased(SqlSource source, string alias) =>
            source switch
            {
                SqlTableSource table when table.Alias == alias => table,
                SqlJoinSource join => TableAliased(join.Left, alias) ?? TableAliased(join.Right, alias),
                _ => null,
            };

        // Spec §3.2 "Set values in the keyed form" (decision 8): the select becomes the derived table of the target's
        // key columns, and each set value is computed in the SET list from the target's own row. Under READ COMMITTED
        // the server re-reads a target row another transaction changed and keeps the derived table's row, so a value
        // computed inside the derived table would write the row's old columns back over the committed change.
        private static UpdateExpression KeyedUpdate(
            EntityElement target,
            string own,
            SelectExpression select,
            List<SqlSetter> setters
        )
        {
            var rebinding = new Rebinding(select.Source!, own);
            SqlSetter[] bound = [.. setters.Select(setter => setter with { Value = rebinding.Value(setter.Value) })];

            IReadOnlyList<RuntimeProperty> key = target.Type.Key!.Properties;
            List<SqlProjection> columns = [];
            List<SqlKeyPair> pairs = [];
            for (int i = 0; i < key.Count; i++)
            {
                string name = "k" + i;
                columns.Add(new SqlProjection(target.Columns[key[i].Index], name));
                pairs.Add(new SqlKeyPair(new SqlColumn(key[i].Column, key[i].StoreType, key[i].Kind), name));
            }
            columns.AddRange(rebinding.Carried);
            return new UpdateExpression(TableOf(target.Type), KeyedTarget, bound)
            {
                Source = select with { Projection = columns },
                SourceAlias = KeyedSource,
                Keys = pairs,
            };
        }

        // The value is typed as the right-hand side of an equality with the column is, and reads the element as a lambda
        // of the source does: a collection subquery in it stays correlated to the element's alias.
        private SqlSetter Setter(MethodCallExpression marker, EntityElement target)
        {
            var property = (LambdaExpression)StripQuotes(marker.Arguments[1]);
            ParameterExpression named = property.Parameters[0];
            string? name = property.Body switch
            {
                MemberExpression { Expression: { } owner } member when owner == named => member.Member.Name,
                _ when IsPropertyCall(property.Body, out MethodCallExpression? call)
                        && call.Arguments[0] == named
                        && call.Arguments[1] is ConstantExpression { Value: string text } => text,
                _ => null,
            };
            int index = name is null ? -1 : IndexOf(target.Type, name);
            if (index < 0 || Bind(property.Body, named) is not { } column)
                throw Refused(property, SetTarget);

            Expression value = StripQuotes(marker.Arguments[2]);
            ParameterExpression parameter = named;
            if (marker.Method.Name == nameof(BulkMarkers.Set))
            {
                var computed = (LambdaExpression)value;
                parameter = computed.Parameters[0];
                value = computed.Body;
            }

            Mapped assigned = expressions.TranslateAssigned(
                value,
                column,
                node => Bind(node, parameter),
                (node, absent) => EntityTest(node, parameter, absent)
            );
            RuntimeProperty written = target.Type.Properties[index];
            return new SqlSetter(new SqlColumn(written.Column, written.StoreType, written.Kind), assigned.Sql);
        }
    }

    // Rebinds a set value, translated in the scope of a keyed statement's source, to the scope of its SET list. A column
    // of the element's own table is read from the target's row; a column of any other source of the select is carried
    // by the derived table, one column per distinct column read, and read from it; a column of a subquery's own source
    // stays. An alias names one source in a whole translation, so the alias alone tells the three apart.
    private sealed class Rebinding(SqlSource scope, string own)
    {
        private readonly Dictionary<(string Table, string Name), SqlColumnRef> carried = [];

        // The derived table's value columns, in the order the set values first read them.
        public List<SqlProjection> Carried { get; } = [];

        // Every node is listed: one passed through unread could keep a column of the source's scope.
        public SqlExpression Value(SqlExpression node) =>
            node switch
            {
                SqlColumnRef column => Column(column),
                SqlParameter or SqlLiteral => node,
                SqlBinary binary => binary with { Left = Value(binary.Left), Right = Value(binary.Right) },
                SqlUnary unary => unary with { Operand = Value(unary.Operand) },
                SqlStringFunction function => function with { Arguments = [.. function.Arguments.Select(Value)] },
                SqlLike like => like with { Match = Value(like.Match), Pattern = Value(like.Pattern) },
                SqlAny any => any with { Item = Value(any.Item), Array = Value(any.Array) },
                SqlCase sqlCase => sqlCase with
                {
                    Branches = [.. sqlCase.Branches.Select(branch => new SqlWhen(Value(branch.When), Value(branch.Then)))],
                    Else = Value(sqlCase.Else),
                },
                SqlCoalesce coalesce => coalesce with { Arguments = [.. coalesce.Arguments.Select(Value)] },
                SqlCast cast => cast with { Operand = Value(cast.Operand) },
                SqlDatePart part => part with { Operand = Value(part.Operand) },
                SqlDateTruncate truncate => truncate with { Operand = Value(truncate.Operand) },
                SqlAtUtc utc => utc with { Operand = Value(utc.Operand) },
                SqlAggregate aggregate => aggregate with
                {
                    Operand = Optional(aggregate.Operand),
                    Filter = Optional(aggregate.Filter),
                },
                SqlExists exists => exists with { Select = Select(exists.Select) },
                SqlScalarSubquery subquery => subquery with { Select = Select(subquery.Select) },
                SqlRowNumber rowNumber => new SqlRowNumber(
                    [.. rowNumber.PartitionBy.Select(Value)],
                    [.. rowNumber.OrderBy.Select(Ordering)]
                ),
                _ => throw new UnreachableException(),
            };

        private SqlExpression? Optional(SqlExpression? node) => node is null ? null : Value(node);

        private SqlOrdering Ordering(SqlOrdering ordering) => ordering with { Expression = Value(ordering.Expression) };

        private SqlColumnRef Column(SqlColumnRef column)
        {
            if (column.Table == own)
                return column with { Table = KeyedTarget };
            if (!scope.Declares(column.Table))
                return column;
            if (!carried.TryGetValue((column.Table, column.Name), out SqlColumnRef? read))
            {
                string name = "v" + Carried.Count;
                Carried.Add(new SqlProjection(column, name));
                read = new SqlColumnRef(KeyedSource, name, column.Kind, column.StoreType, column.MayBeNull);
                carried.Add((column.Table, column.Name), read);
            }
            return read;
        }

        // A correlated subquery reads the outer row anywhere: its list, its filters, its joins' conditions and the
        // selects of its derived tables and set operands.
        private SelectExpression Select(SelectExpression select) =>
            select with
            {
                Source = select.Source is { } source ? Source(source) : null,
                Predicate = Optional(select.Predicate),
                GroupBy = [.. select.GroupBy.Select(Value)],
                Having = Optional(select.Having),
                Orderings = [.. select.Orderings.Select(Ordering)],
                Limit = Optional(select.Limit),
                Offset = Optional(select.Offset),
                Projection = [.. select.Projection.Select(item => item with { Expression = Value(item.Expression) })],
            };

        private SqlSource Source(SqlSource source) =>
            source switch
            {
                SqlTableSource or SqlRawSource => source,
                SqlDerivedSource derived => derived with { Select = Select(derived.Select) },
                SqlSetSource set => set with { Left = Select(set.Left), Right = Select(set.Right) },
                SqlJoinSource join => join with { Left = Source(join.Left), Right = Source(join.Right), On = Optional(join.On) },
                _ => throw new UnreachableException(),
            };
    }
}
