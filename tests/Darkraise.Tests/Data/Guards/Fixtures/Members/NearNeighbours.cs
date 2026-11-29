using System.Reflection;

namespace Darkraise.Tests.Data.Guards.Fixtures.Members;

// Members that sit next to a forbidden one and are allowed: none of these may be reported.
internal static class NearNeighbours
{
    internal static object? GetGenericArguments() => typeof(List<int>).GetGenericArguments();

    internal static object? TypeOfConstructedGeneric() => typeof(List<int>);

    internal static object? ActivatorCreateInstanceGeneric() => Activator.CreateInstance<object>();

    internal static object? PropertyName(PropertyInfo property) => property.Name;

    internal static object? FieldGetValue(FieldInfo field) => field.GetValue(null);

    internal static object? CreateDelegate(MethodInfo method) => method.CreateDelegate<Func<string, string?>>();

    internal static object? ConstructorInvokerInvoke(ConstructorInfo constructor) =>
        ConstructorInvoker.Create(constructor).Invoke();

    internal static object? ObjectGetType() => new object().GetType();
}
