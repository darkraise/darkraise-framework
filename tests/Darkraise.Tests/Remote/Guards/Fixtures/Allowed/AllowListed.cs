using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Allowed;

// One member per allow list RG2 and RG3 have, and two RG1 members that no allow list excuses.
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
