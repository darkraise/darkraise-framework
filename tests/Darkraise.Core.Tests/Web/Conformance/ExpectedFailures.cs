namespace Darkraise.Tests.Web.Conformance;

/// <summary>
/// The cases of an outside suite that fail for a known reason: groups of ids, each group under a <c>#</c> line that
/// says why. A listed case that passes is as wrong as an unlisted one that fails, so the list only ever shrinks.
/// </summary>
internal static class ExpectedFailures
{
    // A directory to write each run's failing cases to, for regrouping the list after a fix.
    private const string ReportVariable = "DARKRAISE_CONFORMANCE_REPORT";
    private const int ShownCases = 8;

    public static HashSet<string> Read(string path)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        bool reasoned = false;
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0)
                reasoned = false;
            else if (line[0] == '#')
                reasoned = true;
            else
            {
                Assert.True(reasoned, $"{line}: no reason above it in {path}");
                Assert.True(ids.Add(line), $"{line}: listed twice in {path}");
            }
        }
        return ids;
    }

    public static void Check(string name, IReadOnlySet<string> expected, IReadOnlyDictionary<string, string> failures)
    {
        Report(name, failures);
        string[] unexpected =
        [
            .. failures.Where(f => !expected.Contains(f.Key)).Select(f => $"{f.Key} fails: {f.Value}"),
            .. expected.Where(id => !failures.ContainsKey(id)).Select(id => $"{id} is listed as failing and passes"),
        ];
        Assert.True(
            unexpected.Length == 0,
            $"{unexpected.Length} surprises in {name}\n{string.Join("\n", unexpected.Take(ShownCases))}"
        );
    }

    private static void Report(string name, IReadOnlyDictionary<string, string> failures)
    {
        if (Environment.GetEnvironmentVariable(ReportVariable) is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        File.WriteAllLines(
            Path.Combine(folder, name.Replace('/', '-') + ".txt"),
            failures.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}\t{f.Value.ReplaceLineEndings("\\n")}")
        );
    }
}
