using System.Globalization;

namespace Darkraise.Tests.Scripting.Conformance;

/// <summary>
/// What of test262 this engine does not claim, and how many of the rest fail where. Lines under a <c>#</c> line that says
/// why: <c>feature NAME</c> and <c>folder PATH</c> are skipped, <c>include FILE</c> skips the tests that load that
/// harness file, and <c>fails PATH COUNT</c> is the number of failing files in a folder (or one file), less those of a longer
/// path listed too.
/// </summary>
internal sealed class Test262Expectations
{
    private readonly HashSet<string> _features = [];
    private readonly HashSet<string> _includes = [];
    private readonly List<string> _folders = [];
    private readonly Dictionary<string, int> _failures = [];

    public static Test262Expectations Read(string path)
    {
        Test262Expectations expected = new();
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;
            string[] words = line.Split(' ');
            switch (words[0])
            {
                case "feature":
                    expected._features.Add(words[1]);
                    break;
                case "include":
                    expected._includes.Add(words[1]);
                    break;
                case "folder":
                    expected._folders.Add(words[1] + "/");
                    break;
                case "fails":
                    expected._failures.Add(words[1], int.Parse(words[2], CultureInfo.InvariantCulture));
                    break;
                default:
                    throw new InvalidDataException(line);
            }
        }
        return expected;
    }

    public bool SkipsFolder(string id) => _folders.Exists(folder => id.StartsWith(folder, StringComparison.Ordinal));

    public bool SkipsFeature(Test262File file) =>
        file.Flags.Contains("module") || file.Features.Overlaps(_features) || file.Includes.Overlaps(_includes);

    public List<string> Compare(IEnumerable<string> failures)
    {
        Dictionary<string, List<string>> found = [];
        foreach (string id in failures.Order(StringComparer.Ordinal))
        {
            string folder = id;
            while (folder.Length > 0 && !_failures.ContainsKey(folder))
                folder = folder[..Math.Max(folder.LastIndexOf('/'), 0)];
            if (!found.TryGetValue(folder, out List<string>? ids))
                found[folder] = ids = [];
            ids.Add(id);
        }

        List<string> surprises = [];
        if (found.TryGetValue("", out List<string>? unlisted))
            surprises.AddRange(unlisted.Select(id => $"{id} fails"));
        foreach ((string folder, int count) in _failures)
        {
            List<string> ids = found.GetValueOrDefault(folder, []);
            if (ids.Count != count)
                surprises.Add($"{folder}: {ids.Count} fail, {count} expected: {string.Join(' ', ids.Take(5))}");
        }
        return surprises;
    }
}
