using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Tests.Data.Guards.Fixtures.Allowed;

// One member per allow list, and one G1 member that no allow list excuses.
internal static class AllowListed
{
    internal static object? Compile(LambdaExpression lambda) => lambda.Compile();

    internal static object? Invoke(PropertyInfo property, object instance) => property.GetValue(instance);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "fixture")]
    internal static object? Suppressed()
    {
        return null;
    }

    internal static object? MakeGenericType() => typeof(List<>).MakeGenericType(typeof(int));
}
