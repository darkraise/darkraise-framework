using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Tests.Data.Guards.Acceptance.Nested;

// The same forbidden member, written where the compiler or the language puts it in a nested type, and in a direct call.
internal static class InLambda
{
    internal static Func<object?> Run() => () => typeof(List<>).MakeGenericType(typeof(int));
}

internal static class InAsync
{
    internal static async Task<object?> Run()
    {
        await Task.Yield();
        return typeof(List<>).MakeGenericType(typeof(int));
    }
}

internal static class InIterator
{
    internal static IEnumerable<object?> Run()
    {
        yield return typeof(List<>).MakeGenericType(typeof(int));
    }
}

internal static class InNestedType
{
    internal sealed class Inner
    {
        internal static object? Run() => typeof(List<>).MakeGenericType(typeof(int));

        internal sealed class Deeper
        {
            internal static object? Run() => typeof(List<>).MakeGenericType(typeof(int));
        }
    }
}

internal static class ByCallMakeGenericType
{
    internal static Type Run(Type type) => type.MakeGenericType(typeof(int));
}

internal static class ByGroupMakeGenericType
{
    internal static Func<Type[], Type> Run(Type type) => type.MakeGenericType;
}

internal static class ByCallCompile
{
    internal static Delegate Run(LambdaExpression lambda) => lambda.Compile();
}

internal static class ByGroupCompile
{
    internal static Func<Delegate> Run(LambdaExpression lambda) => lambda.Compile;
}

internal static class ByCallInvoke
{
    internal static object? Run(MethodBase method) => method.Invoke(null, null);
}

internal static class ByGroupInvoke
{
    internal static Func<object?, object?[]?, object?> Run(MethodBase method) => method.Invoke;
}

// The allow lists: Compile and Invoke, each written in the four shapes, one outermost type per shape.
internal static class CompilesInLambda
{
    internal static Func<object?> Run(LambdaExpression lambda) => () => lambda.Compile();
}

internal static class CompilesInAsync
{
    internal static async Task<object?> Run(LambdaExpression lambda)
    {
        await Task.Yield();
        return lambda.Compile();
    }
}

internal static class CompilesInIterator
{
    internal static IEnumerable<object?> Run(LambdaExpression lambda)
    {
        yield return lambda.Compile();
    }
}

internal static class CompilesInNestedType
{
    internal sealed class Inner
    {
        internal static object? Run(LambdaExpression lambda) => lambda.Compile();
    }
}

internal static class InvokesInLambda
{
    internal static Func<object?> Run(MethodBase method) => () => method.Invoke(null, null);
}

internal static class InvokesInAsync
{
    internal static async Task<object?> Run(MethodBase method)
    {
        await Task.Yield();
        return method.Invoke(null, null);
    }
}

internal static class InvokesInIterator
{
    internal static IEnumerable<object?> Run(MethodBase method)
    {
        yield return method.Invoke(null, null);
    }
}

internal static class InvokesInNestedType
{
    internal sealed class Inner
    {
        internal static object? Run(MethodBase method) => method.Invoke(null, null);
    }
}

internal static class SuppressesInNestedType
{
    internal sealed class Inner
    {
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
        internal static object? Run() => null;
    }
}
