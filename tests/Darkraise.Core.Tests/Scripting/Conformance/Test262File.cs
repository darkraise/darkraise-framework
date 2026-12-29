namespace Darkraise.Tests.Scripting.Conformance;

/// <summary>One test of test262 and what its front matter says about running it.</summary>
internal sealed class Test262File
{
    private Test262File(string id, string source)
    {
        Id = id;
        Source = source;
    }

    /// <summary>The path under test262's <c>test</c> folder.</summary>
    public string Id { get; }

    public string Source { get; }

    public HashSet<string> Flags { get; private set; } = [];

    public HashSet<string> Features { get; private set; } = [];

    public HashSet<string> Includes { get; private set; } = [];

    /// <summary>The phase a test must fail in (<c>parse</c>, <c>resolution</c>, <c>runtime</c>), or null.</summary>
    public string? NegativePhase { get; private set; }

    public string? NegativeType { get; private set; }

    /// <summary>The source behind the front matter.</summary>
    public string Body { get; private set; } = "";

    public static Test262File Read(string id, string source)
    {
        Test262File file = new(id, source);
        int start = source.IndexOf("/*---", StringComparison.Ordinal);
        int end = start < 0 ? -1 : source.IndexOf("---*/", start, StringComparison.Ordinal);
        file.Body = end < 0 ? source : source[(end + 5)..];
        if (end < 0)
            return file;
        string[] lines = source[(start + 5)..end].ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith("flags:", StringComparison.Ordinal))
                file.Flags = List(lines, i);
            else if (line.StartsWith("features:", StringComparison.Ordinal))
                file.Features = List(lines, i);
            else if (line.StartsWith("includes:", StringComparison.Ordinal))
                file.Includes = List(lines, i);
            else if (line.StartsWith("negative:", StringComparison.Ordinal))
            {
                while (++i < lines.Length && lines[i].StartsWith(' '))
                {
                    string[] pair = lines[i].Split(':', 2, StringSplitOptions.TrimEntries);
                    if (pair[0] == "phase")
                        file.NegativePhase = pair[1];
                    else if (pair[0] == "type")
                        file.NegativeType = pair[1];
                }
                i--;
            }
        }
        return file;
    }

    // Either [a, b], possibly over several lines, or an indented list of "- a".
    private static HashSet<string> List(string[] lines, int at)
    {
        string value = lines[at][(lines[at].IndexOf(':') + 1)..].Trim();
        if (value.StartsWith('['))
        {
            while (!value.Contains(']') && ++at < lines.Length)
                value += lines[at];
            return
            [
                .. value.Trim('[', ']', ' ').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
            ];
        }
        HashSet<string> items = [];
        while (++at < lines.Length && lines[at].TrimStart().StartsWith("- ", StringComparison.Ordinal))
            items.Add(lines[at].TrimStart()[2..].Trim());
        return items;
    }
}
