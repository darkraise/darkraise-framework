// CA2263: the non-generic Activator.CreateInstance(Type) is a member rule G1 forbids, so its fixture has to call it.
#pragma warning disable CA2263

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace Darkraise.Tests.Data.Guards.Acceptance.Members;

// One type per member the rules G1 to G4 name, each holding one method Run that makes that one reference.
internal static class UsesEmit
{
    internal static object? Run() => typeof(AssemblyBuilder);
}

internal static class UsesMakeGenericType
{
    internal static object? Run() => typeof(List<>).MakeGenericType(typeof(int));
}

internal static class UsesMakeGenericMethod
{
    internal static object? Run(MethodInfo method) => method.MakeGenericMethod(typeof(int));
}

internal static class UsesActivatorCreateInstance
{
    internal static object? Run() => Activator.CreateInstance(typeof(object));
}

internal static class UsesTypeGetType
{
    internal static object? Run() => Type.GetType("System.Object");
}

internal static class UsesLambdaCompile
{
    internal static object? Run(LambdaExpression lambda) => lambda.Compile();
}

internal static class UsesExpressionCompile
{
    internal static object? Run(Expression<Func<int>> expression) => expression.Compile();
}

internal static class UsesPropertyGetValue
{
    internal static object? Run(PropertyInfo property, object target) => property.GetValue(target);
}

internal static class UsesPropertySetValue
{
    internal static void Run(PropertyInfo property, object target, object value) => property.SetValue(target, value);
}

internal static class UsesFieldSetValue
{
    internal static void Run(FieldInfo field, object target, object value) => field.SetValue(target, value);
}

internal static class UsesMethodBaseInvoke
{
    internal static object? Run(MethodBase method, object target) => method.Invoke(target, null);
}

internal static class UsesConstructorInfoInvoke
{
    internal static object? Run(ConstructorInfo constructor) => constructor.Invoke(null);
}

internal static class UsesMethodInvokerInvoke
{
    internal static object? Run(MethodInvoker invoker, object target) => invoker.Invoke(target);
}

internal static class UsesConstructorInvokerInvoke
{
    internal static object? Run(ConstructorInfo constructor) => ConstructorInvoker.Create(constructor).Invoke();
}

internal static class UsesDelegateDynamicInvoke
{
    internal static object? Run(Delegate target) => target.DynamicInvoke();
}

internal static class UsesTypeInvokeMember
{
    internal static object? Run(Type type, object target) =>
        type.InvokeMember("ToString", BindingFlags.InvokeMethod, null, target, null, CultureInfo.InvariantCulture);
}

internal static class UsesSuppressMessage
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Run() => null;
}
