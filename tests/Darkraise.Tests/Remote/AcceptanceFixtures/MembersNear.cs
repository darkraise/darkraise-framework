using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Tests.Remote.Acceptance.Near;

internal static class UsesGetGenericArguments
{
    internal static Type[] Run(Type type) => type.GetGenericArguments();
}

internal static class UsesConstructedGenericTypeOf
{
    internal static object? Run() => typeof(List<int>);
}

internal static class UsesActivatorGeneric
{
    internal static object? Run() => Activator.CreateInstance<object>();
}

internal static class UsesObjectGetType
{
    internal static Type Run(object value) => value.GetType();
}

internal static class UsesTypeGetTypeFromHandle
{
    internal static Type? Run() => Type.GetTypeFromHandle(typeof(int).TypeHandle);
}

internal static class UsesGetGenericTypeDefinition
{
    internal static Type Run() => typeof(List<int>).GetGenericTypeDefinition();
}

internal static class UsesMakeArrayType
{
    internal static Type Run() => typeof(int).MakeArrayType();
}

internal static class UsesGenericMethodDefinition
{
    internal static MethodInfo Run(MethodInfo method) => method.GetGenericMethodDefinition();
}

internal static class UsesExpressionLambdaWithoutCompile
{
    internal static LambdaExpression Run() => Expression.Lambda(Expression.Constant(1));
}

internal static class UsesPropertyName
{
    internal static string Run(PropertyInfo property) => property.Name;
}

internal static class UsesFieldGetValue
{
    internal static object? Run(FieldInfo field, object target) => field.GetValue(target);
}

internal static class UsesGenericCreateDelegate
{
    internal static Func<int> Run(MethodInfo method) => method.CreateDelegate<Func<int>>();
}

internal static class UsesTypedDelegateInvoke
{
    internal static int Run(Func<int> target) => target.Invoke();
}

internal static class UsesSuppressMessageOfAnotherKind
{
    [SuppressMessage("Design", "CA1000", Justification = "fixture")]
    internal static object? Run() => null;
}
