using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Darkraise.Remote;
using Darkraise.Tests.Remote.Surface;

namespace Darkraise.Tests.Remote;

// What the module's documents say in tables and lists, held to the code: the contents list, the namespaces and the limits of
// its README, the promise at each enumeration, and the pages of the repository that name the module.
public sealed class RemoteDocumentationTests
{
    private const string Readme = "src/Darkraise/Remote/README.md";
    private const string Promise =
        "<remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>";

    // An application gives these and never reads one of the module's.
    private static readonly string[] GivenEnumerations =
    [
        "HostKeyAnswer",
        "HostKeyDecision",
        "SshSessionType",
        "SshTerminalMode",
        "TelnetCommand",
    ];

    private static string[] Lines => File.ReadAllLines(RepositoryFiles.Path(Readme));

    [Fact]
    public void Readme_has_a_contents_list_of_its_headings() => Assert.Equal([], ContentsFaults(Lines));

    [Fact]
    public void Readme_names_every_public_type()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        Assert.Equal([], NamespaceFaults(Lines));
    }

    [Fact]
    public void Readme_has_the_default_of_every_limit()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        Assert.Equal([], LimitFaults(Lines));
    }

    // `Info.UsesLegacy`: the first name is a type of the module or a property of one, and the second a member of that.
    [Fact]
    public void Readme_names_only_members_that_there_are()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        string text = string.Join('\n', Lines);
        Assert.Equal([], MemberFaults(text));
        Assert.Equal(["Shell.Command", "Info.Legacy"], MemberFaults(text + "\n`Shell.Command` and `Info.Legacy`"));
    }

    // Without this a check that sees nothing would be green.
    [Theory]
    [InlineData("contents", "- [Tunnels](#tunnels)", "- [Tunnel](#tunnel)")]
    [InlineData("namespaces", "| `Darkraise.Remote.Ssh.Channels` |", "| `Darkraise.Remote.Ssh.Channel` | `SshChannel` |")]
    [InlineData("limits", "| `MaxChannels` |", "| `MaxChannel` | 1,024 | nothing |")]
    public void A_line_too_many_and_one_too_few_are_found(string table, string line, string another)
    {
        if (table != "contents" && !RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        string[] lines = Lines;
        int index = Array.FindIndex(lines, candidate => candidate.StartsWith(line, StringComparison.Ordinal));
        Assert.True(index >= 0, $"The README has no line that starts with {line}");

        Assert.NotEmpty(FaultsOf(table, [.. lines[..index], .. lines[(index + 1)..]]));
        Assert.NotEmpty(FaultsOf(table, [.. lines[..index], another, .. lines[index..]]));
    }

    [Fact]
    public void A_wrong_default_is_found()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            return;
        }

        string[] lines = [.. Lines.Select(line => line.Replace("| 256 MiB, 4 GiB, 64 |", "| 256 MiB, 4 MiB, 64 |"))];

        Assert.Equal(["MaxKeyDerivationWork: 4194304 in the README, 4294967296 in the code"], LimitFaults(lines));
    }

    [Fact]
    public void Each_enumeration_that_a_program_reads_says_that_it_may_grow()
    {
        var declaration = new Regex(@"^public enum (\w+)", RegexOptions.Multiline);
        List<string> found = [];
        List<string> silent = [];
        string root = RepositoryFiles.Path("src/Darkraise/Remote");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            if (declaration.Match(text) is { Success: true } match)
            {
                string name = match.Groups[1].Value;
                found.Add(name);
                // RemotePhase has the sentence in a paragraph of longer remarks.
                string sentence = Promise.Replace("<remarks>", "").Replace("</remarks>", "");
                if (!GivenEnumerations.Contains(name) && !text[..match.Index].Contains(sentence, StringComparison.Ordinal))
                {
                    silent.Add(name);
                }
            }
        }

        Assert.Equal([], silent);
        Assert.Equal([], GivenEnumerations.Except(found));
        Assert.True(found.Count > 20, $"Only {found.Count} enumerations were found.");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("src/Darkraise/README.md")]
    [InlineData("CHANGELOG.md")]
    [InlineData("docs/guides/samples.md")]
    [InlineData("docs/guides/projects.md")]
    [InlineData("docs/guides/commands.md")]
    [InlineData("docs/guides/ci.md")]
    public void Each_page_names_the_module_with_a_link(string page)
    {
        string text = File.ReadAllText(RepositoryFiles.Path(page));

        Assert.Matches(@"\]\([^)\s]*Darkraise/Remote/README\.md\)", text);
        Assert.DoesNotContain("DRREMOTE001", text);
    }

    [Fact]
    public void The_package_names_the_module()
    {
        string project = File.ReadAllText(RepositoryFiles.Path("src/Darkraise/Darkraise.csproj"));

        Assert.Matches("<Description>[^<]*SSH[^<]*</Description>", project);
        Assert.Matches("<PackageTags>[^<]*;ssh;sftp;[^<]*</PackageTags>", project);
    }

    [Fact]
    public void The_readme_does_not_speak_of_an_experiment()
    {
        string text = string.Join('\n', Lines);

        Assert.DoesNotContain("xperimental", text);
        Assert.DoesNotContain("DRREMOTE001", text);
    }

    private static List<string> FaultsOf(string table, string[] readme) =>
        table switch
        {
            "contents" => ContentsFaults(readme),
            "namespaces" => NamespaceFaults(readme),
            _ => LimitFaults(readme),
        };

    // The anchor of a heading is GitHub's: small letters, a hyphen for each space, and of other signs `-` and `_` alone.
    private static List<string> ContentsFaults(string[] readme)
    {
        IEnumerable<string> headings = readme
            .Where(line => line.StartsWith("## ", StringComparison.Ordinal) && line != "## Contents")
            .Select(line => line[3..])
            .Select(heading => $"- [{heading}](#{AnchorOf(heading)})");
        return Differences(headings, Section(readme, "## Contents").Where(line => line.StartsWith('-')), isOrdered: true);
    }

    private static string AnchorOf(string heading) =>
        string.Concat(
            heading
                .ToLowerInvariant()
                .Where(sign => char.IsLetterOrDigit(sign) || sign is ' ' or '-' or '_')
                .Select(sign => sign == ' ' ? '-' : sign)
        );

    private static List<string> NamespaceFaults(string[] readme)
    {
        IEnumerable<string> types = RemoteSurfaceRules
            .Types(typeof(RemoteException).Assembly, "Darkraise.Remote")
            .Select(type => type.FullName!);
        IEnumerable<string> named = Rows(readme, "## Namespaces")
            .SelectMany(cells => Names(cells[1]).Select(name => $"{Names(cells[0]).Single()}.{name}"));
        return Differences(types, named, isOrdered: false);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Read where no member is trimmed.")]
    private static List<string> LimitFaults(string[] readme)
    {
        PropertyInfo[] limits =
        [
            .. typeof(RemoteLimits)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.PropertyType == typeof(int) || property.PropertyType == typeof(long)),
        ];
        List<string> named = [];
        List<string> faults = [];
        foreach (string[] cells in Rows(readme, "## Bounded input"))
        {
            List<string> names = Names(cells[0]);
            long[] values = Numbers(cells[1]);
            named.AddRange(names);
            if (names.Count != values.Length)
            {
                faults.Add($"{cells[0]}: {names.Count} names and {values.Length} defaults");
                continue;
            }

            foreach ((string name, long value) in names.Zip(values))
            {
                object? actual = limits.FirstOrDefault(property => property.Name == name)?.GetValue(RemoteLimits.Default);
                if (actual is not null && Convert.ToInt64(actual, CultureInfo.InvariantCulture) != value)
                {
                    faults.Add($"{name}: {value} in the README, {actual} in the code");
                }
            }
        }

        return [.. Differences(limits.Select(property => property.Name), named, isOrdered: false), .. faults];
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Read where no member is trimmed.")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Read where no member is trimmed.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Read where no member is trimmed.")]
    private static List<string> MemberFaults(string readme)
    {
        string[] others = ["Darkraise", "FileMode", "TimeSpan", "Timeout"];
        Type[] types = [.. RemoteSurfaceRules.Types(typeof(RemoteException).Assembly, "Darkraise.Remote")];
        ILookup<string, Type> owners = types
            .Select(type => (type.Name, Type: type))
            .Concat(
                types.SelectMany(type => type.GetProperties()).Select(property => (property.Name, Type: property.PropertyType))
            )
            .ToLookup(owner => owner.Name, owner => owner.Type);
        string prose = Regex.Replace(readme, "^```.*?^```", "", RegexOptions.Multiline | RegexOptions.Singleline);
        return
        [
            .. Regex
                .Matches(prose, @"`(([A-Z]\w+)\.([A-Z]\w+))[^`]*`")
                .Where(match => !others.Contains(match.Groups[2].Value))
                .Where(match => !owners[match.Groups[2].Value].Any(owner => owner.GetMember(match.Groups[3].Value).Length > 0))
                .Select(match => match.Groups[1].Value),
        ];
    }

    // The defaults of a cell. What stands in brackets or behind "at least" is none.
    private static long[] Numbers(string cell) =>
        [
            .. Regex
                .Matches(Regex.Replace(cell, @"\([^)]*\)|, at least.*", ""), @"(\d{1,3}(?:,\d{3})*)(?: (KiB|MiB|GiB))?")
                .Select(match =>
                    long.Parse(match.Groups[1].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture)
                    << match.Groups[2].Value switch
                    {
                        "KiB" => 10,
                        "MiB" => 20,
                        "GiB" => 30,
                        _ => 0,
                    }
                ),
        ];

    private static List<string> Differences(IEnumerable<string> code, IEnumerable<string> readme, bool isOrdered)
    {
        string[] expected = [.. code];
        string[] actual = [.. readme];
        List<string> faults =
        [
            .. expected.Except(actual).Select(entry => $"not in the README: {entry}"),
            .. actual.Except(expected).Select(entry => $"in the README alone: {entry}"),
            .. actual.GroupBy(entry => entry).Where(group => group.Count() > 1).Select(group => $"twice: {group.Key}"),
        ];
        if (isOrdered && faults.Count == 0 && !expected.SequenceEqual(actual))
        {
            faults.Add("not in the order of the headings");
        }

        return faults;
    }

    private static IEnumerable<string> Section(string[] readme, string heading) =>
        readme.SkipWhile(line => line != heading).Skip(1).TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal));

    // The cells of each row of the section's table but the first two, its head.
    private static IEnumerable<string[]> Rows(string[] readme, string heading) =>
        Section(readme, heading)
            .Where(line => line.StartsWith('|'))
            .Skip(2)
            .Select(line => line.Trim('|').Split('|', StringSplitOptions.TrimEntries));

    // What stands between two backticks is a name.
    private static List<string> Names(string cell) => [.. cell.Split('`').Where((_, index) => index % 2 == 1)];
}
