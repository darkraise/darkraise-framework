using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Data.AotSpike;

/// <summary>Four ways to build a projected object per row without runtime code generation.</summary>
public static class Projections
{
    private static readonly MethodInfo GetInt32 = typeof(RowReader).GetMethod(nameof(RowReader.GetInt32))!;
    private static readonly MethodInfo GetString = typeof(RowReader).GetMethod(nameof(RowReader.GetString))!;
    private static readonly MethodInfo GetDecimal = typeof(RowReader).GetMethod(nameof(RowReader.GetDecimal))!;

    /// <summary>Properties the bound path met whose getter the trimmer removed.</summary>
    public static int MissingGetters { get; private set; }

    /// <summary>Rewrites the selector to read from the reader and compiles it (the interpreter under NativeAOT).</summary>
    public static Func<RowReader, TResult> Compiled<TEntity, TResult>(Expression<Func<TEntity, TResult>> selector)
    {
        var reader = Expression.Parameter(typeof(RowReader), "reader");
        var body = new ReaderRewriter(selector.Parameters[0], reader).Visit(selector.Body);
        return Expression.Lambda<Func<RowReader, TResult>>(body, reader).Compile();
    }

    /// <summary>ConstructorInfo.Invoke and PropertyInfo.SetValue with boxed values.</summary>
    public static Func<RowReader, TResult> Reflected<TEntity, TResult>(Expression<Func<TEntity, TResult>> selector)
    {
        switch (selector.Body)
        {
            case NewExpression { Constructor: { } constructor } created:
            {
                var ordinals = Ordinals(created.Arguments);
                return reader =>
                {
                    var arguments = new object?[ordinals.Length];
                    for (var i = 0; i < ordinals.Length; i++)
                    {
                        arguments[i] = reader.GetValue(ordinals[i]);
                    }

                    return (TResult)constructor.Invoke(arguments);
                };
            }

            case MemberInitExpression { NewExpression.Constructor: { } constructor } init:
            {
                var properties = init.Bindings.Select(b => (PropertyInfo)b.Member).ToArray();
                var ordinals = Ordinals(init.Bindings.Select(b => ((MemberAssignment)b).Expression));
                return reader =>
                {
                    var result = constructor.Invoke(null);
                    for (var i = 0; i < ordinals.Length; i++)
                    {
                        properties[i].SetValue(result, reader.GetValue(ordinals[i]));
                    }

                    return (TResult)result;
                };
            }

            default:
                throw new NotSupportedException($"Projection {selector.Body.NodeType} is not supported.");
        }
    }

    /// <summary>ConstructorInvoker with boxed arguments: for anonymous types, which have no setters.</summary>
    public static Func<RowReader, TResult> Invoker<TEntity, TResult>(Expression<Func<TEntity, TResult>> selector)
    {
        if (selector.Body is not NewExpression { Constructor: { } constructor } created)
        {
            throw new NotSupportedException("The invoker path needs a constructor call.");
        }

        var ordinals = Ordinals(created.Arguments);
        var invoker = ConstructorInvoker.Create(constructor);
        return reader =>
        {
            var arguments = new object?[ordinals.Length];
            for (var i = 0; i < ordinals.Length; i++)
            {
                arguments[i] = reader.GetValue(ordinals[i]);
            }

            return (TResult)invoker.Invoke(arguments.AsSpan());
        };
    }

    /// <summary>ConstructorInvoker plus the typed column binders: for member-initialized classes, no boxing per value.</summary>
    public static Func<RowReader, TResult> Bound<TEntity, TResult>(Expression<Func<TEntity, TResult>> selector, EnumRegistry enums)
        where TResult : class
    {
        if (selector.Body is not MemberInitExpression { NewExpression.Constructor: { } constructor } init)
        {
            throw new NotSupportedException("The bound path needs a member initializer.");
        }

        var invoker = ConstructorInvoker.Create(constructor);
        var binders = new ColumnBinder<TResult>[init.Bindings.Count];
        for (var i = 0; i < binders.Length; i++)
        {
            var assignment = (MemberAssignment)init.Bindings[i];
            var ordinal = RowReader.OrdinalOf(((MemberExpression)assignment.Expression).Member.Name);
            var target = (PropertyInfo)assignment.Member;
            MissingGetters += target.GetMethod is null ? 1 : 0;
            binders[i] = EntityShapeBuilder.CreateBinder<TResult>(target, ordinal, enums);
        }

        return reader =>
        {
            var result = (TResult)invoker.Invoke();
            for (var i = 0; i < binders.Length; i++)
            {
                binders[i].Read(reader, result);
            }

            return result;
        };
    }

    private static int[] Ordinals(IEnumerable<Expression> columns) =>
        columns.Select(c => RowReader.OrdinalOf(((MemberExpression)c).Member.Name)).ToArray();

    private sealed class ReaderRewriter(ParameterExpression entity, ParameterExpression reader) : ExpressionVisitor
    {
        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression != entity || node.Member is not PropertyInfo property)
            {
                return base.VisitMember(node);
            }

            var method =
                property.PropertyType == typeof(int) ? GetInt32
                : property.PropertyType == typeof(string) ? GetString
                : property.PropertyType == typeof(decimal) ? GetDecimal
                : throw new NotSupportedException($"No reader method for {property.PropertyType}.");
            return Expression.Call(reader, method, Expression.Constant(RowReader.OrdinalOf(property.Name)));
        }
    }
}
