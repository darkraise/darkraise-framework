using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>
/// The context's explicit loads (spec §3.9): each navigation's query is a LINQ query over the context's sets, built in
/// code generic over the owner and target types that the model's visitors reach, so it runs as any query does.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class NavigationLoader(DbContext context) : INavigationLoader
{
    /// <inheritdoc/>
    public IQueryable Query(InternalEntry entry, string navigation) => Build(entry, navigation).Query;

    /// <inheritdoc/>
    public async Task LoadAsync(InternalEntry entry, string navigation, CancellationToken cancellationToken)
    {
        Plan plan = Build(entry, navigation);
        if (plan.Available)
            await plan.Load(cancellationToken).ConfigureAwait(false);
        entry.Loaded[InternalEntry.LoadedSlot(entry.EntityType, navigation)] = true;
    }

    private Plan Build(InternalEntry entry, string navigation)
    {
        var builder = new Builder(context, entry, navigation);
        entry.EntityType.Accept(builder);
        return builder.Result!;
    }

    // The navigation's query; whether the value it loads by is there; the load, which runs the query or, for a skip
    // navigation, the include that also tracks the join rows.
    private sealed record Plan(IQueryable Query, bool Available, Func<CancellationToken, Task> Load);

    private sealed class Builder(DbContext context, InternalEntry entry, string navigation) : IEntityTypeVisitor
    {
        public Plan? Result { get; set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TOwner
        >(RuntimeEntityType<TOwner> type)
            where TOwner : class
        {
            RuntimeEntityType target =
                type.FindNavigation(navigation)?.TargetType
                ?? type.SkipNavigations.First(skip => skip.Name == navigation).TargetType;
            target.AcceptRelated(new Related<TOwner>(this, context, type, (TOwner)entry.Entity));
        }

        public InternalEntry Entry => entry;

        public string Navigation => navigation;
    }

    private sealed class Related<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TOwner
    >(Builder builder, DbContext context, RuntimeEntityType<TOwner> type, TOwner owner) : IRelatedTypeVisitor<TOwner>
        where TOwner : class
    {
        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TTarget
        >(RuntimeEntityType<TTarget> target)
            where TTarget : class
        {
            RuntimeNavigation? reference = type.FindNavigation(builder.Navigation);
            if (reference is { IsCollection: false } && reference.ForeignKey!.DependentToPrincipal == reference)
            {
                builder.Result = Principal<TTarget>(reference.ForeignKey);
                return;
            }

            // Every other navigation is reached from the owner's key: the owner is never a dependent here.
            EntityTracker tracker = context.StateManager.TrackerOf(type);
            bool available = !(builder.Entry.State == EntityState.Added && tracker.IsUnassigned(builder.Entry));
            ParameterExpression parameter = Expression.Parameter(typeof(TOwner), "e");
            Expression? keyed = null;
            ConstantExpression self = Expression.Constant(owner, typeof(TOwner));
            foreach (RuntimeProperty key in type.RequiredKey.Properties)
            {
                PropertyInfo property = typeof(TOwner).GetProperty(key.Name)!;
                Expression equal = Expression.Equal(
                    Expression.Property(parameter, property),
                    Expression.Property(self, property)
                );
                keyed = keyed is null ? equal : Expression.AndAlso(keyed, equal);
            }
            IQueryable<TOwner> owners = context.Set<TOwner>().Where(Expression.Lambda<Func<TOwner, bool>>(keyed!, parameter));
            MemberExpression reached = Expression.Property(parameter, typeof(TOwner).GetProperty(builder.Navigation)!);

            if (reference is { IsCollection: false })
            {
                ParameterExpression dependent = Expression.Parameter(typeof(TTarget), "d");
                IQueryable<TTarget> one = owners
                    .Select(Expression.Lambda<Func<TOwner, TTarget>>(reached, parameter))
                    .Where(
                        Expression.Lambda<Func<TTarget, bool>>(
                            Expression.NotEqual(dependent, Expression.Constant(null, typeof(TTarget))),
                            dependent
                        )
                    );
                builder.Result = new Plan(one, available, token => one.ToListAsync(token));
                return;
            }

            Expression<Func<TOwner, IEnumerable<TTarget>>> path = Expression.Lambda<Func<TOwner, IEnumerable<TTarget>>>(
                reached,
                parameter
            );
            IQueryable<TTarget> many = owners.SelectMany(path);
            builder.Result = reference is null
                ? new Plan(many, available, token => owners.Include(path).ToListAsync(token))
                : new Plan(many, available, token => many.ToListAsync(token));
        }

        // The principal a dependent's foreign key names, by the principal's key; a null foreign-key value matches nothing.
        private Plan Principal<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TTarget
        >(RuntimeForeignKey foreignKey)
            where TTarget : class
        {
            EntityTracker tracker = context.StateManager.TrackerOf(type);
            ParameterExpression parameter = Expression.Parameter(typeof(TTarget), "e");
            Expression? matches = null;
            bool available = true;
            for (int i = 0; i < foreignKey.Properties.Count; i++)
            {
                RuntimeProperty key = foreignKey.PrincipalKey.Properties[i];
                ScalarValue value = tracker.Get(builder.Entry, foreignKey.Properties[i].Index);
                Expression column = Expression.Property(parameter, typeof(TTarget).GetProperty(key.Name)!);
                Expression equal;
                if (value.IsNull)
                {
                    // A null foreign key names no principal: the query matches nothing, and the load sends nothing.
                    available = false;
                    equal = Expression.Constant(false);
                }
                else
                {
                    equal = Expression.Equal(column, Expression.Constant(ScalarBoxing.Box(value, key.ClrType), column.Type));
                }
                matches = matches is null ? equal : Expression.AndAlso(matches, equal);
            }
            IQueryable<TTarget> principal = context
                .Set<TTarget>()
                .Where(Expression.Lambda<Func<TTarget, bool>>(matches!, parameter));
            return new Plan(principal, available, token => principal.ToListAsync(token));
        }
    }
}
