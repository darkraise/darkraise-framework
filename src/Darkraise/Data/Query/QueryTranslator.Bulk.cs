using System.Diagnostics;
using System.Linq.Expressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string BulkTarget = "a bulk statement changes entities of the model that are mapped to a table.";

    private const string SetTarget =
        "a set property is a mapped scalar property of the element, written e => e.Property or e => EF.Property<T>(e, name).";

    private const string KeylessFilter = "a keyless entity type takes a bulk statement only over a plain filter.";
    private const string NoSetter = "ExecuteUpdateAsync needs at least one SetProperty call.";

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

            if (terminal == TerminalOperator.ExecuteUpdate && markers.Count == 0)
                throw new InvalidOperationException(NoSetter);

            List<SqlSetter> setters = [];
            HashSet<RuntimeProperty> written = [];
            foreach (MethodCallExpression marker in markers)
                setters.Add(Setter(marker, target, written));

            // The keyed form joins the target by its key.
            BulkForm form = Classify();
            if (form == BulkForm.Keyed && target.Type.Key is null)
                throw Refused(query, KeylessFilter);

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
            bool delete = terminal == TerminalOperator.ExecuteDelete;
            if (form == BulkForm.Keyed)
            {
                if (delete)
                    return translated with { Delete = KeyedDelete(target, select) };
                return translated with { Update = KeyedUpdate(target, select, setters) };
            }

            var table = (SqlTableSource)source;
            if (delete)
                return translated with
                {
                    Delete = new DeleteExpression(table.Table, table.Alias) { Predicate = select.Predicate },
                };
            // A counter the save bumps is bumped by a bulk update too, after every other setter, which reads the old value
            // (spec §3.7).
            if (target.Type.RowVersion is { IsClientBumped: true } version)
                setters.Add(Bump(target.Type, version, (SqlColumnRef)target.Columns[version.Index]));
            return translated with
            {
                Update = new UpdateExpression(table.Table, table.Alias, setters) { Predicate = select.Predicate },
            };
        }

        // Direct: the select is the target's table alone and its predicate. A join (a reference navigation read by the
        // source or by a set value), a derived table, a raw SQL root, a set operation, paging or Distinct is keyed. A
        // keyed select keeps its ordering and paging inside the derived table.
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

        // Whether the element's row is its table's row: its columns are that table's columns of the same names, read
        // from the table or through derived tables and set operations that all read it so. The row a raw SQL text
        // returns for a key need not be the table's (spec §3.2, the raw SQL root rule).
        private static bool ReadsTable(RuntimeEntityType type, SqlExpression[] columns, SqlSource? scope)
        {
            if (columns is not [SqlColumnRef first, ..] || scope is null)
                return false;
            var names = new string[columns.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (columns[i] is not SqlColumnRef column || column.Table != first.Table)
                    return false;
                names[i] = column.Name;
            }

            switch (Aliased(scope, first.Table))
            {
                case SqlTableSource table:
                    return table.Table == TableOf(type) && names.SequenceEqual(type.Properties.Select(p => p.Column));
                case SqlDerivedSource derived:
                    return Reads(derived.Select);
                case SqlSetSource set:
                    return Reads(set.Left) && Reads(set.Right);
                default:
                    return false;
            }

            bool Reads(SelectExpression select)
            {
                var items = new SqlExpression[names.Length];
                for (int i = 0; i < items.Length; i++)
                {
                    if (select.Projection.FirstOrDefault(item => item.Alias == names[i]) is not { } item)
                        return false;
                    items[i] = item.Expression;
                }
                return ReadsTable(type, items, select.Source);
            }
        }

        // The source a select reads under an alias; a derived table's own sources are not the select's.
        private static SqlSource? Aliased(SqlSource source, string alias) =>
            source switch
            {
                SqlJoinSource join => Aliased(join.Left, alias) ?? Aliased(join.Right, alias),
                _ => source.Alias == alias ? source : null,
            };

        // Spec §3.2 "Set values in the keyed form" (decision 8): the select becomes the derived table of the target's
        // key columns, and each set value is computed in the SET list from the target's own row. Under READ COMMITTED
        // the server re-reads a target row another transaction changed and keeps the derived table's row, so a value
        // computed inside the derived table would write the row's old columns back over the committed change.
        private static UpdateExpression KeyedUpdate(EntityElement target, SelectExpression select, List<SqlSetter> setters)
        {
            Dictionary<(string Table, string Name), string> own = [];
            if (ReadsTable(target.Type, target.Columns, select.Source))
            {
                for (int i = 0; i < target.Columns.Length; i++)
                {
                    var column = (SqlColumnRef)target.Columns[i];
                    own[(column.Table, column.Name)] = target.Type.Properties[i].Column;
                }
            }
            var rebinding = new Rebinding(select.Source!, own);
            List<SqlSetter> bound = [.. setters.Select(setter => setter with { Value = rebinding.Value(setter.Value) })];
            // The counter is bumped from the target's own row, as in the direct form (spec §3.7).
            if (target.Type.RowVersion is { IsClientBumped: true } version)
            {
                var column = new SqlColumnRef(KeyedTarget, version.Column, version.Kind, version.StoreType, false);
                bound.Add(Bump(target.Type, version, column));
            }

            List<SqlProjection> columns = [];
            IReadOnlyList<SqlKeyPair> pairs = Keys(target, columns);
            columns.AddRange(rebinding.Carried);
            return new UpdateExpression(TableOf(target.Type), KeyedTarget, bound)
            {
                Source = select with { Projection = columns },
                SourceAlias = KeyedSource,
                Keys = pairs,
            };
        }

        private static DeleteExpression KeyedDelete(EntityElement target, SelectExpression select)
        {
            List<SqlProjection> columns = [];
            IReadOnlyList<SqlKeyPair> pairs = Keys(target, columns);
            return new DeleteExpression(TableOf(target.Type), KeyedTarget)
            {
                Source = select with { Projection = columns },
                SourceAlias = KeyedSource,
                Keys = pairs,
            };
        }

        // The derived table selects the element's key columns as k0, k1, … whatever the source projected, and the
        // target's key equals them.
        private static List<SqlKeyPair> Keys(EntityElement target, List<SqlProjection> columns)
        {
            IReadOnlyList<RuntimeProperty> key = target.Type.Key!.Properties;
            List<SqlKeyPair> pairs = [];
            for (int i = 0; i < key.Count; i++)
            {
                string name = "k" + i;
                columns.Add(new SqlProjection(target.Columns[key[i].Index], name));
                pairs.Add(new SqlKeyPair(new SqlColumn(key[i].Column, key[i].StoreType, key[i].Kind), name));
            }
            return pairs;
        }

        // CASE WHEN v = 4294967295 THEN 0 ELSE v + 1 END: the counter's next value, wrapping as an int unsigned must.
        private static SqlSetter Bump(RuntimeEntityType entity, RuntimeProperty version, SqlColumnRef column)
        {
            string type = version.StoreType;
            var wraps = new SqlBinary(
                SqlOperator.Equal,
                column,
                new SqlLiteral(SqlLiteralKind.UInt32Max),
                ScalarKind.Boolean,
                "boolean",
                false
            );
            var next = new SqlBinary(SqlOperator.Add, column, new SqlLiteral(SqlLiteralKind.One), version.Kind, type, false);
            return new SqlSetter(
                new SqlColumn(version.Column, type, version.Kind),
                new SqlCase([new SqlWhen(wraps, new SqlLiteral(SqlLiteralKind.Zero))], next, version.Kind, type, false),
                entity.DisplayName + "." + version.Name
            )
            {
                IsBump = true,
            };
        }

        // The value is typed as the right-hand side of an equality with the column is, and reads the element as a lambda
        // of the source does: a collection subquery in it stays correlated to the element's alias.
        private SqlSetter Setter(MethodCallExpression marker, EntityElement target, HashSet<RuntimeProperty> set)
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
            RuntimeProperty written = target.Type.Properties[index];
            string qualified = target.Type.DisplayName + "." + written.Name;
            if (written.IsRowVersion)
            {
                throw new InvalidOperationException(
                    qualified
                        + (
                            written.IsClientBumped
                                ? " is the row version, which every update bumps."
                                : " is the row version, which the database writes."
                        )
                );
            }
            if (!set.Add(written))
                throw new InvalidOperationException("ExecuteUpdateAsync sets " + qualified + " more than once.");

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
            return new SqlSetter(new SqlColumn(written.Column, written.StoreType, written.Kind), assigned.Sql, qualified);
        }
    }

    // Rebinds a set value, translated in the scope of a keyed statement's source, to the scope of its SET list. A column
    // of the element whose row is the table's (own, by the alias and name the select reads it under, to the table's
    // column) is read from the target's row; any other column of a source of the select is carried by the derived
    // table, one column per distinct column read, and read from it; a column of a subquery's own source stays. An alias
    // names one source in a whole translation, so the alias tells a subquery's column from the select's.
    private sealed class Rebinding(SqlSource scope, Dictionary<(string Table, string Name), string> own)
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
            if (own.TryGetValue((column.Table, column.Name), out string? name))
                return column with { Table = KeyedTarget, Name = name };
            if (!scope.Declares(column.Table))
                return column;
            if (!carried.TryGetValue((column.Table, column.Name), out SqlColumnRef? read))
            {
                string carry = "v" + Carried.Count;
                Carried.Add(new SqlProjection(column, carry));
                read = column with { Table = KeyedSource, Name = carry };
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
