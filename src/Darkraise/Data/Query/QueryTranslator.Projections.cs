using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

internal static partial class QueryTranslator
{
    private sealed partial class Translation
    {
        // The shaper reads by ordinal only: each element's plan names the columns it reads in the outermost select list.
        private ProjectionPlan Plan(Element element, ref int next)
        {
            switch (element)
            {
                case EntityElement entity:
                    return EntityPlan(entity, ref next);
                case ScalarElement scalar:
                    return new ScalarProjection(scalar.Value.Sql.Kind, next++, scalar.ClrType, scalar.Source);
                case NewElement creation:
                    var arguments = new ProjectionPlan[creation.Arguments.Length];
                    for (int i = 0; i < arguments.Length; i++)
                        arguments[i] = Plan(creation.Arguments[i], ref next);
                    var bindings = new (PropertyInfo, ProjectionPlan)[creation.Bindings.Length];
                    for (int i = 0; i < bindings.Length; i++)
                        bindings[i] = (creation.Bindings[i].Property, Plan(creation.Bindings[i].Value, ref next));
                    return new NewProjection(creation.Constructor, arguments, bindings, creation.ClrType, creation.Source);
                case GroupElement group:
                    throw Refused(group.Call, "the groups of a GroupJoin cannot be part of a query's result.");
                case CollectionElement collection:
                    return CarriedPlan(collection, ref next);
                default:
                    throw new UnreachableException();
            }
        }

        // An entity's columns, then each include's target with its own includes, then the join row it crosses.
        private static EntityProjection EntityPlan(EntityElement entity, ref int next)
        {
            int[] ordinals = [.. Enumerable.Range(next, entity.Columns.Length)];
            next += ordinals.Length;
            List<IncludePlan> includes = [];
            foreach (IncludedElement included in entity.Included ?? [])
            {
                EntityProjection target = EntityPlan(included.Target, ref next);
                EntityProjection? row = null;
                if (included.Row is { } crossed)
                {
                    row = new EntityProjection(
                        crossed.Type,
                        [.. Enumerable.Range(next, crossed.Columns.Length)],
                        crossed.Type.DisplayName
                    )
                    {
                        Optional = true,
                    };
                    next += crossed.Columns.Length;
                }
                includes.Add(
                    new IncludePlan(included.Node, target, row, InternalEntry.LoadedSlot(entity.Type, included.Node.Name))
                );
            }
            return new EntityProjection(entity.Type, ordinals, entity.Type.DisplayName)
            {
                Optional = entity.Optional,
                Includes = includes,
            };
        }

        // A Select's result may carry collections (spec §3.8), told apart by the key of the one keyed entity it reads
        // when no join or UNION ALL repeats that entity; any other selector reads none.
        private Element Selected(LambdaExpression selector, bool result = false)
        {
            if (!result)
                return Build(selector.Body, selector.Parameters[0]);
            selectIdentity =
                element is EntityElement { Type.Key: { } key } entity && !RepeatsRoots(source)
                    ? [.. key.Properties.Select(property => entity.Columns[property.Index])]
                    : null;
            return Build(selector.Body, selector.Parameters[0], depth: 0);
        }

        // A selector's body becomes the new element: an object creation keeps its parts, a path into the current
        // element keeps what it reaches, and anything else is one translated value. Depth: 0 for a Select's whole
        // result, 1 for its direct member, deeper inside a nested object; negative where no collection is carried.
        private Element Build(Expression body, ParameterExpression parameter, int depth = -1)
        {
            if (depth >= 0 && Carried(body, parameter, depth) is { } carried)
                return carried;
            int inner = depth < 0 ? depth : depth + 1;
            string printed = QueryPrinter.Print(body, sensitive);
            if (Resolve(body, parameter) is { } reached)
            {
                // A further Select carries a collection on only as a direct member of its result, or as the result.
                if (Carries(reached) && depth != 0 && !(depth == 1 && reached is CollectionElement))
                    throw Refused(body, depth < 0 ? CollectionPosition : CollectionShape);
                return reached is ScalarElement scalar ? scalar with { Source = printed } : reached;
            }
            switch (body)
            {
                case NewExpression creation:
                    return New(creation, [], parameter, printed, inner);
                case MemberInitExpression init:
                    var bindings = new (PropertyInfo, Element)[init.Bindings.Count];
                    for (int i = 0; i < bindings.Length; i++)
                    {
                        if (init.Bindings[i] is not MemberAssignment { Member: PropertyInfo property } assignment)
                            throw Refused(init, "an initializer translates only property assignments.");
                        bindings[i] = (property, Build(assignment.Expression, parameter, inner));
                    }
                    return New(init.NewExpression, bindings, parameter, printed, inner);
                default:
                    Mapped value = expressions.Translate(
                        body,
                        node => Bind(node, parameter),
                        (node, absent) => EntityTest(node, parameter, absent)
                    );
                    return new ScalarElement(value, body.Type, printed);
            }
        }

        private NewElement New(
            NewExpression creation,
            (PropertyInfo, Element)[] bindings,
            ParameterExpression parameter,
            string printed,
            int depth
        )
        {
            ConstructorInfo constructor =
                creation.Constructor
                ?? throw Refused(creation, "a value type created without a constructor cannot be projected.");
            Element[] arguments = [.. creation.Arguments.Select(argument => Build(argument, parameter, depth))];
            return new NewElement(constructor, arguments, creation.Members, bindings, creation.Type, printed);
        }

        // The element a path from the lambda's parameter reaches: the current element, a part of a projection made
        // earlier, an entity's column or the entity a reference navigation joins; null for any other node.
        private Element? Resolve(Expression node, ParameterExpression? parameter)
        {
            if (node is ParameterExpression bound && scope.TryGetValue(bound, out Element? scoped))
                return scoped;
            if (node == parameter)
                return element;
            if (IsPropertyCall(node, out MethodCallExpression? call))
            {
                if (Resolve(call.Arguments[0], parameter) is not EntityElement owner)
                    return null;
                if (call.Arguments[1] is not ConstantExpression { Value: string name })
                    throw Refused(call, "the property name of EF.Property must be a constant.");
                Element reachedByName =
                    Member(owner, name, call)
                    ?? throw Refused(
                        call,
                        $"the entity type {owner.Type.DisplayName} has no property or navigation of that name."
                    );
                return Typed(call, reachedByName);
            }
            if (node is not MemberExpression { Expression: { } path } member || Resolve(path, parameter) is not { } reached)
                return null;
            switch (reached)
            {
                case EntityElement entity:
                    return Member(entity, member.Member.Name, node) ?? throw Refused(node, "the property is not mapped.");
                case NewElement creation:
                    return Part(creation, member.Member) ?? throw Refused(node, "the member is not set by the projection.");
                case GroupingElement grouping when member.Member.Name == nameof(IGrouping<object, object>.Key):
                    return grouping.Key;
                case CollectionElement:
                    throw Refused(path, FilterBeforeSelect);
                default:
                    return null;
            }
        }

        // EF.Property<T> reads a property as T: its own type or that type's Nullable<T>, or a type the navigation's
        // target is.
        private Element Typed(MethodCallExpression call, Element reached)
        {
            Type requested = call.Type;
            switch (reached)
            {
                case ScalarElement scalar:
                    Type own = Nullable.GetUnderlyingType(scalar.ClrType) ?? scalar.ClrType;
                    if ((Nullable.GetUnderlyingType(requested) ?? requested) != own)
                        throw Mistyped(call, scalar.ClrType);
                    return scalar with { ClrType = requested };
                case EntityElement entity when !requested.IsAssignableFrom(entity.Type.ClrType):
                    throw Mistyped(call, entity.Type.ClrType);
                default:
                    return reached;
            }
        }

        private NotSupportedException Mistyped(MethodCallExpression call, Type actual) =>
            Refused(call, $"the property's type is {QueryPrinter.TypeName(actual)}, not {QueryPrinter.TypeName(call.Type)}.");

        // A property's column, or the entity a reference navigation joins; null for a name the type does not have.
        private Element? Member(EntityElement entity, string name, Expression node)
        {
            int index = IndexOf(entity.Type, name);
            if (index >= 0)
            {
                RuntimeProperty property = entity.Type.Properties[index];
                Type clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                string column = entity.Type.DisplayName + "." + property.Name;
                var mapped = new Mapped(entity.Columns[index], clrType.IsEnum ? clrType : null, column);
                return new ScalarElement(mapped, property.ClrType, column);
            }
            if (entity.Type.FindNavigation(name) is { } navigation)
                return navigation.IsCollection ? throw Refused(node, CollectionPosition) : Join(entity, navigation);
            if (entity.Type.SkipNavigations.Any(skip => skip.Name == name))
                throw Refused(node, CollectionPosition);
            return null;
        }

        // `x == null` for an entity x: a dependent's reference navigation tests the foreign key, with no join; any
        // other entity tests its key, which only a LEFT JOIN that found no row leaves NULL. Null for a scalar.
        private SqlExpression? EntityTest(Expression node, ParameterExpression parameter, bool absent)
        {
            if (
                node is MemberExpression { Expression: { } path } member
                && Resolve(path, parameter) is EntityElement owner
                && owner.Type.FindNavigation(member.Member.Name) is { IsCollection: false, ForeignKey: { } key } navigation
                && ReferenceEquals(key.DependentToPrincipal, navigation)
            )
            {
                return NullTest([.. key.Properties.Select(p => owner.Columns[p.Index])], absent);
            }
            if (Resolve(node, parameter) is EntityElement { Type.Key: { } entityKey } entity)
                return NullTest([entity.Columns[entityKey.Properties[0].Index]], absent);
            return null;
        }

        // Absent: some column is NULL; present: none is.
        private static SqlExpression NullTest(SqlExpression[] columns, bool absent)
        {
            SqlExpression? test = null;
            foreach (SqlExpression column in columns)
            {
                var check = new SqlUnary(
                    absent ? SqlUnaryOperator.IsNull : SqlUnaryOperator.IsNotNull,
                    column,
                    ScalarKind.Boolean,
                    "boolean",
                    false
                );
                test = test is null
                    ? check
                    : ExpressionTranslator.Logical(absent ? SqlOperator.Or : SqlOperator.And, test, check);
            }
            return test!;
        }

        // An anonymous type's member is its constructor argument; a record's or DTO's property is the constructor
        // parameter of the same name (case ignored) or its assignment.
        private static Element? Part(NewElement creation, MemberInfo member)
        {
            if (creation.Members is { } members)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i].Name == member.Name)
                        return creation.Arguments[i];
                }
            }
            foreach ((PropertyInfo property, Element value) in creation.Bindings)
            {
                if (property.Name == member.Name)
                    return value;
            }
            ParameterInfo[] parameters = creation.Constructor.GetParameters();
            for (int i = 0; i < parameters.Length; i++)
            {
                if (string.Equals(parameters[i].Name, member.Name, StringComparison.OrdinalIgnoreCase))
                    return creation.Arguments[i];
            }
            return null;
        }

        // The lambda's parameter is the current element: a scalar is its value; an entity or an object is read through
        // its members.
        private Mapped? Bind(Expression node, ParameterExpression parameter) =>
            (
                EntityEquality(node, parameter)
                // g.Count() is the group's aggregate, not a subquery over the group's replayed rows.
                ?? (
                    node is MethodCallExpression aggregate
                    && IsAggregate(aggregate)
                    && ChainStart(aggregate) is ParameterExpression
                        ? GroupRead(aggregate, parameter)
                        : null
                )
                ?? BindSequence(node, parameter)
                ?? (node is MethodCallExpression call ? GroupRead(call, parameter) ?? Unbound(call) : null)
            )
                is { } read
                ? read
                : Resolve(node, parameter) switch
                {
                    null => null,
                    ScalarElement scalar => scalar.Value,
                    EntityElement => throw Refused(node, "an entity cannot be used as a value."),
                    CollectionElement => throw Refused(node, FilterBeforeSelect),
                    _ => throw Refused(node, "an object cannot be used as a value."),
                };

        // Spec §3.10: ==, != and Equals with an operand of an entity type compare the entities' keys; null when the node
        // compares no entity. A null value is the existing null test.
        private Mapped? EntityEquality(Expression node, ParameterExpression parameter)
        {
            (Expression Left, Expression Right, bool Equal)? compared = node switch
            {
                BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } binary => (
                    binary.Left,
                    binary.Right,
                    binary.NodeType == ExpressionType.Equal
                ),
                MethodCallExpression
                {
                    Method.Name: nameof(Equals),
                    Method.IsStatic: false,
                    Object: { } receiver,
                    Arguments: [var argument],
                } call when call.Type == typeof(bool) => (receiver, argument, true),
                _ => null,
            };
            if (compared is not var (leftNode, rightNode, equal))
                return null;
            Expression left = Unboxed(leftNode);
            Expression right = Unboxed(rightNode);
            RuntimeEntityType? leftType = model.FindEntityType(StaticType(left));
            RuntimeEntityType? rightType = model.FindEntityType(StaticType(right));
            if (leftType is null && rightType is null)
                return null;
            RuntimeEntityType type = ComparedType(node, leftType ?? rightType!, leftType is null ? left : right);

            if (left is SlotExpression nullLeft && expressions.IsNull(nullLeft))
                return Mapped.Predicate(EntityTest(right, parameter, equal) ?? throw Refused(right, Uncomparable));
            if (right is SlotExpression nullRight && expressions.IsNull(nullRight))
                return Mapped.Predicate(EntityTest(left, parameter, equal) ?? throw Refused(left, Uncomparable));
            return Mapped.Predicate(KeyComparison(KeyOf(left, type, parameter), KeyOf(right, type, parameter), equal));
        }

        private const string Uncomparable =
            "only an entity of the query, a reference navigation or a captured entity is compared by key.";

        // The entity type both operands must have: the other operand's static type is that type or object (a captured
        // object is checked when its value is known); a keyless type has no key to compare.
        private RuntimeEntityType ComparedType(Expression node, RuntimeEntityType type, Expression other)
        {
            Type otherType = StaticType(other);
            RuntimeEntityType? otherEntity = model.FindEntityType(otherType);
            if (
                otherEntity is not null
                    ? otherEntity != type
                    : otherType != typeof(object) && !otherType.IsAssignableFrom(type.ClrType)
            )
                throw Refused(node, "operands of different entity types are never equal; compare entities of one type.");
            if (type.Key is null)
                throw Refused(node, $"the entity type {type.DisplayName} has no key, so its entities cannot be compared.");
            return type;
        }

        // An entity's key parts: the columns of an entity of the query, a dependent's reference navigation read as its
        // foreign-key columns with no join, or one parameter per key part read from a captured entity.
        private SqlExpression[] KeyOf(Expression node, RuntimeEntityType type, ParameterExpression parameter)
        {
            IReadOnlyList<RuntimeProperty> key = type.Key!.Properties;
            if (node is SlotExpression slot)
            {
                string source = QueryPrinter.Print(slot, sensitive);
                var parts = new SqlExpression[key.Count];
                for (int i = 0; i < parts.Length; i++)
                {
                    RuntimeProperty property = key[i];
                    var parameterKey = new ParameterKey(slot.Index, (int)ValueTransform.None, i + 1);
                    expressions.Plan(
                        new ParameterPlan(parameterKey, ValueTransform.None, property.Kind, property.StoreType, source)
                        {
                            Entity = type,
                            Property = property.Index,
                        }
                    );
                    parts[i] = new SqlParameter(parameterKey, property.Kind, property.StoreType, false);
                }
                return parts;
            }
            if (
                node is MemberExpression { Expression: { } path } member
                && Resolve(path, parameter) is EntityElement owner
                && owner.Type.FindNavigation(member.Member.Name) is { IsCollection: false, ForeignKey: { } foreignKey } navigation
                && ReferenceEquals(foreignKey.DependentToPrincipal, navigation)
            )
            {
                return [.. foreignKey.Properties.Select(p => owner.Columns[p.Index])];
            }
            if (Resolve(node, parameter) is EntityElement entity)
                return [.. key.Select(p => entity.Columns[p.Index])];
            throw Refused(node, Uncomparable);
        }

        // Equal: every key part equal; not equal: some part differs. Null semantics make two absent entities equal.
        private static SqlExpression KeyComparison(SqlExpression[] left, SqlExpression[] right, bool equal)
        {
            SqlExpression? test = null;
            for (int i = 0; i < left.Length; i++)
            {
                var part = new SqlBinary(
                    equal ? SqlOperator.Equal : SqlOperator.NotEqual,
                    left[i],
                    right[i],
                    ScalarKind.Boolean,
                    "boolean",
                    left[i].MayBeNull || right[i].MayBeNull
                );
                test = test is null ? part : ExpressionTranslator.Logical(equal ? SqlOperator.And : SqlOperator.Or, test, part);
            }
            return test!;
        }

        // (object)x for an entity x, as C# writes a comparison of an entity with an object.
        private static Expression Unboxed(Expression node) =>
            node is UnaryExpression { NodeType: ExpressionType.Convert } convert && convert.Type == typeof(object)
                ? convert.Operand
                : node;

        // A slot's type before a conversion to object it was captured with.
        private static Type StaticType(Expression node) =>
            node is SlotExpression { Template: UnaryExpression { NodeType: ExpressionType.Convert } convert }
            && convert.Type == typeof(object)
                ? convert.Operand.Type
                : node.Type;

        private static SqlExpression[] Expressions(Element element) =>
            element switch
            {
                EntityElement { Included: { } included } entity =>
                [
                    .. entity.Columns,
                    .. included.SelectMany(include =>
                        (SqlExpression[])[.. Expressions(include.Target), .. include.Row?.Columns ?? []]
                    ),
                ],
                EntityElement entity => entity.Columns,
                ScalarElement scalar => [scalar.Value.Sql],
                NewElement creation =>
                [
                    .. creation.Arguments.SelectMany(Expressions),
                    .. creation.Bindings.SelectMany(binding => Expressions(binding.Value)),
                ],
                GroupElement group => group.OuterKey,
                CollectionElement collection => CarriedExpressions(collection),
                _ => throw new UnreachableException(),
            };
    }
}
