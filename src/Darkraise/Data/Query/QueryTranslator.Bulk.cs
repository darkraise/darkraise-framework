using System.Linq.Expressions;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private const string BulkTarget = "a bulk statement changes entities of the model that are mapped to a table.";

    private const string SetTarget =
        "a set property is a mapped scalar property of the element, written e => e.Property or e => EF.Property<T>(e, name).";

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

            if (Classify() == BulkForm.Keyed)
                throw new NotSupportedException("This source needs a keyed bulk statement, which is not translated.");

            // The set values travel as the select's list, so that they and the predicate take C#'s null semantics as a
            // query's do.
            var table = (SqlTableSource)source;
            SqlProjection[] values = [.. setters.Select(setter => new SqlProjection(setter.Value, null))];
            TranslatedQuery translated = Done(
                Current(values.Length == 0 ? [new SqlProjection(new SqlLiteral(SqlLiteralKind.One), null)] : values),
                BulkResult.Instance
            );
            SelectExpression select = translated.Select;
            if (terminal == TerminalOperator.ExecuteDelete)
                return translated with
                {
                    Delete = new DeleteExpression(table.Table, table.Alias) { Predicate = select.Predicate },
                };
            for (int i = 0; i < setters.Count; i++)
                setters[i] = setters[i] with { Value = select.Projection[i].Expression };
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
}
