// CA2263: the non-generic Activator.CreateInstance(Type) is a member RG1 forbids, so its fixture has to call it.
#pragma warning disable CA2263

using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Tests.Remote.Acceptance.Allow;

internal static class Invoker
{
    internal static object? Run(MethodBase method) => method.Invoke(null, null);
}

internal static class InvokerAndGeneric
{
    internal static object? Run(MethodBase method) => method.Invoke(null, null);

    internal static object? Generic() => typeof(List<>).MakeGenericType(typeof(int));
}

internal static class InvokerAndOtherInvoker
{
    internal static object? Run(MethodBase method) => method.Invoke(null, null);

    internal static object? Other(PropertyInfo property, object target) => property.GetValue(target);
}

internal static class Suppressing
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Run() => null;

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Other() => null;
}

internal static class Unlisted
{
    internal static object? Invoke(MethodBase method) => method.Invoke(null, null);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Suppress() => null;
}
