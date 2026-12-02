using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>Reads the property names a builder lambda names.</summary>
[Experimental("DRDATA001")]
internal static class MemberExpressions
{
    /// <summary>
    /// The names of a member access on the lambda's parameter whose type is the lambda's return type, or (when
    /// <paramref name="allowComposite"/>) of a member access converted to <see cref="object"/> or of each member of an
    /// anonymous type of such accesses.
    /// </summary>
    /// <exception cref="ArgumentException">The lambda is anything else; the message names the expression.</exception>
    public static IReadOnlyList<string> PropertyNames(LambdaExpression lambda, bool allowComposite)
    {
        ArgumentNullException.ThrowIfNull(lambda);
        ParameterExpression parameter = lambda.Parameters[0];
        Expression body = lambda.Body;
        if (
            allowComposite
            && body is UnaryExpression { NodeType: ExpressionType.Convert } convert
            && convert.Type == typeof(object)
        )
            body = convert.Operand;
        if (TryName(body, parameter, out string? name))
        {
            if (!allowComposite && body.Type != lambda.ReturnType)
            {
                throw new ArgumentException(
                    $"The expression '{lambda}' names a property of type {body.Type.Name} as {lambda.ReturnType.Name}; "
                        + "call Property with the property's own type.",
                    nameof(lambda)
                );
            }
            return [name];
        }
        if (allowComposite && body is NewExpression { Members: not null, Arguments.Count: > 0 } created)
        {
            string[] names = new string[created.Arguments.Count];
            for (int i = 0; i < names.Length; i++)
            {
                if (!TryName(created.Arguments[i], parameter, out string? member))
                    throw Invalid(lambda, allowComposite);
                names[i] = member;
            }
            return names;
        }
        throw Invalid(lambda, allowComposite);
    }

    private static bool TryName(Expression expression, ParameterExpression parameter, [NotNullWhen(true)] out string? name)
    {
        if (expression is MemberExpression { Member: PropertyInfo property } access && access.Expression == parameter)
        {
            name = property.Name;
            return true;
        }
        name = null;
        return false;
    }

    private static ArgumentException Invalid(LambdaExpression lambda, bool allowComposite) =>
        new(
            allowComposite
                ? $"The expression '{lambda}' must name a property of the entity ('o => o.Id') or an anonymous type of its properties ('o => new {{ o.A, o.B }}')."
                : $"The expression '{lambda}' must name a property of the entity, as in 'o => o.Name'.",
            nameof(lambda)
        );
}
