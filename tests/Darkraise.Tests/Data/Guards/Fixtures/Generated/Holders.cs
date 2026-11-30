using System.Reflection;

namespace Darkraise.Tests.Data.Guards.Fixtures.Generated;

// Code the compiler moves into a nested type (a lambda, a state machine) or that a nested type declares still belongs
// to the outermost type that wrote it.
internal sealed class LambdaHolder
{
    internal static Type Run()
    {
        Func<Type> make = () => typeof(List<>).MakeGenericType(typeof(int));
        return make();
    }
}

internal sealed class AsyncHolder
{
    internal static async Task RunAsync(List<object> sink)
    {
        await Task.Yield();
        sink.Add(typeof(List<>).MakeGenericType(typeof(int)));
    }
}

internal sealed class IteratorHolder
{
    internal static IEnumerable<Type> Run()
    {
        Type made = typeof(List<>).MakeGenericType(typeof(int));
        yield return made;
    }
}

internal sealed class NestedHolder
{
    internal static class Inner
    {
        internal static Type Run() => typeof(List<>).MakeGenericType(typeof(int));
    }
}

internal sealed class MethodGroupHolder
{
    internal static Func<Type[], Type> Run()
    {
        Func<Type[], Type> make = typeof(List<>).MakeGenericType;
        return make;
    }
}

internal sealed class AllowedAsyncHolder
{
    internal static async Task RunAsync(PropertyInfo property, object instance, List<object?> sink)
    {
        await Task.Yield();
        sink.Add(property.GetValue(instance));
    }
}
