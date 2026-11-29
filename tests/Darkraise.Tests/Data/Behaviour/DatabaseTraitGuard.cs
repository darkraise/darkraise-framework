using System.Reflection;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

internal static class DatabaseTraitGuard
{
    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    public static IReadOnlyList<string> Outside(IEnumerable<Type> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        List<string> found = [];
        foreach (Type type in types)
        {
            if (type == typeof(BehaviourSuiteTests))
                continue;
            if (CarriesTheTrait(type))
                found.Add(type.FullName!);
            foreach (MethodInfo method in type.GetMethods(Declared))
            {
                if (CarriesTheTrait(method))
                    found.Add($"{type.FullName}.{method.Name}");
            }
        }
        return found;
    }

    private static bool CarriesTheTrait(MemberInfo member) =>
        member
            .GetCustomAttributes<TraitAttribute>(inherit: false)
            .Any(trait => trait.Name == "Category" && trait.Value == "Database");
}
