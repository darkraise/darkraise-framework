using System.Reflection;

namespace Darkraise.Tests.Data.Guards;

// The fixture namespaces in this assembly, each a root that breaks or nearly breaks one rule.
internal static class GuardFixtures
{
    public const string Root = "Darkraise.Tests.Data.Guards.Fixtures";

    private static readonly Dictionary<string, string> None = [];

    public static Assembly Assembly => typeof(GuardFixtures).Assembly;

    public static GuardRules Rules(string root) =>
        new(Root + "." + root, Root + ".Core.Logging", Root + ".Core.DependencyInjection", None, None, None);
}
