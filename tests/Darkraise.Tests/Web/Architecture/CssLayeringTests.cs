using Darkraise.Css;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Tests.Web.Architecture;

// D1: Darkraise.Css references only the BCL, Darkraise.Text.Html and Darkraise.Text.Unicode.
public sealed class CssLayeringTests
{
    private const string Css = "Darkraise.Css";

    private static readonly string[] Allowed = [Css, "Darkraise.Text.Html", "Darkraise.Text.Unicode", "System", "Microsoft", "<"];

    [Fact]
    public void Css_references_only_the_bcl_html_and_unicode()
    {
        Type[] module = [.. typeof(StyleSheet).Assembly.GetTypes().Where(type => In(type.Namespace, Css))];
        Assert.NotEmpty(module);

        var convictions = new List<string>();
        foreach (Type type in module)
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (referenced.Assembly != typeof(StyleSheet).Assembly)
                continue;
            if (!Allowed.Any(ns => In(referenced.Namespace ?? "<", ns)))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal) || root == "<" && ns == "<");
}
