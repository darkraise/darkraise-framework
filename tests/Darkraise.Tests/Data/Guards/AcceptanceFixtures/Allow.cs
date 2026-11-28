// CA2263: the non-generic Activator.CreateInstance(Type) is a member rule G1 forbids, so its fixture has to call it.
#pragma warning disable CA2263

using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Tests.Data.Guards.Acceptance.Allow;

// Compiles only.
internal static class Compiler
{
    internal static object? Run(LambdaExpression lambda) => lambda.Compile();
}

// Compiles, and also builds a generic type at run time.
internal static class CompilerAndGeneric
{
    internal static object? Run(LambdaExpression lambda) => lambda.Compile();

    internal static object? Generic() => typeof(List<>).MakeGenericType(typeof(int));
}

// Invokes only.
internal static class Invoker
{
    internal static object? Run(MethodBase method) => method.Invoke(null, null);
}

// Invokes, and also compiles.
internal static class InvokerAndCompiler
{
    internal static object? Run(MethodBase method) => method.Invoke(null, null);

    internal static object? Compile(LambdaExpression lambda) => lambda.Compile();
}

// Suppresses on Run, which also creates an instance of a runtime type, and on Other.
internal static class Suppressing
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Run() => Activator.CreateInstance(typeof(object));

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Other() => null;
}

// On no list.
internal static class Unlisted
{
    internal static object? Compile(LambdaExpression lambda) => lambda.Compile();

    internal static object? Invoke(MethodBase method) => method.Invoke(null, null);
}
