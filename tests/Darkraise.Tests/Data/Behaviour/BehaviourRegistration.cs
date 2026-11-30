using System.Reflection;
using Darkraise.Data.Testing;

namespace Darkraise.Tests.Data.Behaviour;

// BehaviourSuite.All is written by hand, so this is what notices a behaviour test that was never added to it.
internal static class BehaviourRegistration
{
    private const string BehaviourNamespace = "Darkraise.Data.Testing.Behaviour";

    internal static IEnumerable<MethodInfo> BehaviourMethods(Assembly assembly) =>
        from type in assembly.GetTypes()
        where
            type.Namespace is { } name
            && (name == BehaviourNamespace || name.StartsWith(BehaviourNamespace + ".", StringComparison.Ordinal))
        from method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        where
            method.ReturnType == typeof(Task)
            && method
                .GetParameters()
                .Select(parameter => parameter.ParameterType)
                .SequenceEqual([typeof(DatabaseServer), typeof(CancellationToken)])
        select method;

    internal static IReadOnlyList<string> Problems(IEnumerable<MethodInfo> methods, IReadOnlyList<BehaviourTest> all)
    {
        MethodInfo[] found = [.. methods];
        List<string> problems = [];
        foreach (MethodInfo method in found)
        {
            int listed = all.Count(test => test.Run.Method == method);
            if (listed == 0)
                problems.Add($"{method.Name} is not in BehaviourSuite.All");
            else if (listed > 1)
                problems.Add($"{method.Name} is listed {listed} times in BehaviourSuite.All");
        }
        foreach (IGrouping<string, MethodInfo> sameName in found.GroupBy(method => method.Name).Where(group => group.Count() > 1))
            problems.Add($"the name {sameName.Key} is shared by {sameName.Count()} behaviour tests");
        return problems;
    }
}
