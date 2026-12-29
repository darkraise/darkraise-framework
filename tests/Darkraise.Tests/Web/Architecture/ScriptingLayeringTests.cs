using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Scripting;
using Xunit;

namespace Darkraise.Tests.Web.Architecture;

// D1: Darkraise.Scripting references only the BCL, and Darkraise.Text.Unicode (itself BCL only) for normalization.
public sealed class ScriptingLayeringTests
{
    private const string Scripting = "Darkraise.Scripting";

    private static readonly string[] Allowed = [Scripting, "Darkraise.Text.Unicode", "System", "Microsoft", "<"];

    [Fact]
    public void Scripting_references_only_the_bcl_and_unicode()
    {
        Type[] module = [.. typeof(ScriptEngine).Assembly.GetTypes().Where(type => In(type.Namespace, Scripting))];
        Assert.NotEmpty(module);

        var convictions = new List<string>();
        foreach (Type type in module)
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (referenced.Assembly != typeof(ScriptEngine).Assembly)
                continue;
            if (!Allowed.Any(ns => In(referenced.Namespace ?? "<", ns)))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal) || root == "<" && ns == "<");
}
