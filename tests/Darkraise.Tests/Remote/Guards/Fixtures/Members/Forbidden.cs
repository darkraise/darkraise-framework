// CA2263: the non-generic Activator.CreateInstance(Type) is the member rule RG1 forbids, so the fixture has to call it.
#pragma warning disable CA2263

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Members;

// One method per member the guard rules forbid. A discarded typeof emits no IL, so each method returns what it names.
internal static class Forbidden
{
    internal static object? EmitType() => typeof(DynamicMethod);

    internal static object? MakeGenericType() => typeof(List<>).MakeGenericType(typeof(int));

    internal static object? MakeGenericMethod(MethodInfo definition) => definition.MakeGenericMethod(typeof(int));

    internal static object? ActivatorCreateInstanceOfType() => Activator.CreateInstance(typeof(object));

    internal static object? TypeGetTypeByName() => Type.GetType("System.Object");

    internal static object? LambdaCompile(LambdaExpression lambda) => lambda.Compile();

    internal static object? ExpressionOfTCompile(Expression<Func<int>> expression) => expression.Compile();

    internal static object? PropertyGetValue(PropertyInfo property, object instance) => property.GetValue(instance);

    internal static object? PropertySetValue(PropertyInfo property, object instance, object value)
    {
        property.SetValue(instance, value);
        return null;
    }

    internal static object? FieldSetValue(FieldInfo field, object instance, object value)
    {
        field.SetValue(instance, value);
        return null;
    }

    internal static object? MethodInvoke(MethodInfo method, object instance, object?[] arguments) =>
        method.Invoke(instance, arguments);

    internal static object? ConstructorInvoke(ConstructorInfo constructor, object?[] arguments) => constructor.Invoke(arguments);

    internal static object? MethodInvokerInvoke(MethodInfo method) => MethodInvoker.Create(method).Invoke(null);

    internal static object? ConstructorInvokerInvoke(ConstructorInfo constructor) =>
        ConstructorInvoker.Create(constructor).Invoke();

    internal static object? DelegateDynamicInvoke(Delegate target) => target.DynamicInvoke();

    internal static object? TypeInvokeMember(Type type, object target) =>
        type.InvokeMember("ToString", BindingFlags.InvokeMethod, null, target, null, CultureInfo.InvariantCulture);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Suppressed()
    {
        return null;
    }
}
