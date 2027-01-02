using Darkraise.Imaging.Tests.Architecture;
using Darkraise.Layout.Painting;
using Xunit;

namespace Darkraise.Tests.Web.Architecture;

// D1: Darkraise.Layout references only the BCL, Darkraise.Css, Darkraise.Text.Html, Darkraise.Text.Fonts and Darkraise.Text.Unicode.
public sealed class LayoutLayeringTests
{
    private const string Layout = "Darkraise.Layout";

    private static readonly string[] Allowed =
    [
        Layout,
        "Darkraise.Css",
        "Darkraise.Text.Html",
        "Darkraise.Text.Fonts",
        "Darkraise.Text.Unicode",
        "System",
        "Microsoft",
        "<",
    ];

    private static readonly HashSet<string?> AllowedTypes = ["Darkraise.Text.Shaping.UnicodeFunctions"];

    [Fact]
    public void Layout_references_only_the_bcl_css_html_fonts_and_unicode()
    {
        Type[] module = [.. typeof(DisplayList).Assembly.GetTypes().Where(type => In(type.Namespace, Layout))];
        Assert.NotEmpty(module);

        var convictions = new List<string>();
        foreach (Type type in module)
        foreach (Type referenced in IlTypeReferences.WithSignatures(type))
        {
            if (referenced.Assembly != typeof(DisplayList).Assembly)
                continue;
            if (AllowedTypes.Contains(referenced.FullName))
                continue;
            if (!Allowed.Any(ns => In(referenced.Namespace ?? "<", ns)))
                convictions.Add($"{type.FullName} -> {referenced.FullName}");
        }

        Assert.True(convictions.Count == 0, string.Join("\n", convictions.Distinct().Order(StringComparer.Ordinal)));
    }

    private static bool In(string? ns, string root) =>
        ns is not null && (ns == root || ns.StartsWith(root + ".", StringComparison.Ordinal) || root == "<" && ns == "<");
}
