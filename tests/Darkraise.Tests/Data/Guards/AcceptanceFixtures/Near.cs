using System.Reflection;

namespace Darkraise.Tests.Data.Guards.Acceptance.Near;

// Near neighbours of the forbidden members: none of these is reported.
internal static class UsesGetGenericArguments
{
    internal static Type[] Run(Type type) => type.GetGenericArguments();
}

internal static class UsesTypeOfConstructedGeneric
{
    internal static object? Run() => typeof(List<int>);
}

internal static class UsesActivatorGeneric
{
    internal static object? Run() => Activator.CreateInstance<object>();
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

internal static class UsesConstructorInvokerInvoke
{
    internal static object? Run(ConstructorInfo constructor) => ConstructorInvoker.Create(constructor).Invoke();
}
