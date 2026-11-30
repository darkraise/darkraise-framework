using System.Globalization;

namespace Darkraise.Tests.Testing.Census;

internal static class BindingComparison
{
    public static IReadOnlyList<string> Differences(IReadOnlyList<CallSite> xunit, IReadOnlyList<CallSite> framework)
    {
        Dictionary<string, List<CallSite>> before = ByPath(xunit);
        Dictionary<string, List<CallSite>> after = ByPath(framework);
        List<string> differences = [];
        foreach (string path in before.Keys.Union(after.Keys).Order(StringComparer.Ordinal))
        {
            List<CallSite> x = before.GetValueOrDefault(path) ?? [];
            List<CallSite> f = after.GetValueOrDefault(path) ?? [];
            if (x.Count != f.Count)
            {
                differences.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{path}: {x.Count} call sites under xunit, {f.Count} under the framework"
                    )
                );
                continue;
            }
            for (int i = 0; i < x.Count; i++)
            {
                if (x[i].Signature != f[i].Signature)
                    differences.Add(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{path} call {x[i].Ordinal}: {x[i].Signature} became {f[i].Signature}"
                        )
                    );
            }
        }
        return differences;
    }

    private static Dictionary<string, List<CallSite>> ByPath(IReadOnlyList<CallSite> sites) =>
        sites
            .GroupBy(site => site.Path, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(site => site.Ordinal).ToList(), StringComparer.Ordinal);
}
