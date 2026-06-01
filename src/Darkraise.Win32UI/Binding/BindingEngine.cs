namespace Darkraise.Win32UI.Binding;

using System.Linq.Expressions;
using System.Reflection;

internal static class BindingEngine
{
    /// <summary>
    /// Extract PropertyInfo from an expression like v => v.Name.
    /// NativeAOT-safe: never calls Expression.Compile().
    /// </summary>
    public static PropertyInfo GetPropertyInfo<TSource, TProp>(Expression<Func<TSource, TProp>> expression)
    {
        if (expression.Body is MemberExpression member && member.Member is PropertyInfo prop)
            return prop;

        // Handle unary (boxing) wrapping
        if (
            expression.Body is UnaryExpression unary
            && unary.Operand is MemberExpression innerMember
            && innerMember.Member is PropertyInfo innerProp
        )
            return innerProp;

        throw new ArgumentException($"Expression '{expression}' does not refer to a property.");
    }

    /// <summary>
    /// Extract just the property name from an expression like v => v.Name.
    /// </summary>
    public static string GetPropertyName<TSource, TProp>(Expression<Func<TSource, TProp>> expression) =>
        GetPropertyInfo(expression).Name;
}
