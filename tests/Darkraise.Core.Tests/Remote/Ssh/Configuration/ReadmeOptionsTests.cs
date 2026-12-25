using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// The README of the module says of each option of an ssh_config file what becomes of it, one list for each group of the table.
public sealed class ReadmeOptionsTests
{
    private const string Heading = "## Reading ssh_config";

    // The words at the head of each list, and the group whose options it has.
    public static TheoryData<string, string> Lists { get; } =
        new()
        {
            { "Applied", nameof(ConfigurationGroup.Applied) },
            { "Applied, and stops the resolver when that is impossible", nameof(ConfigurationGroup.Required) },
            { "Never applied, and stops the resolver", nameof(ConfigurationGroup.Refused) },
            { "Never applied, and reported", nameof(ConfigurationGroup.Reported) },
            { "Never applied, reported, and not OpenSSH's own", nameof(ConfigurationGroup.Foreign) },
        };

    [Theory]
    [MemberData(nameof(Lists))]
    public void Each_list_has_the_options_of_its_group(string head, string group)
    {
        IEnumerable<string> options = ConfigurationKeywords
            .All.Where(keyword => keyword.Group.ToString() == group)
            .Select(keyword => keyword.Name);

        Assert.Equal(options.Order(StringComparer.Ordinal), NamesBehind(head));
    }

    [Fact]
    public void Every_group_that_has_an_option_has_a_list() =>
        Assert.Equal(
            ConfigurationKeywords.All.Select(keyword => keyword.Group.ToString()).Distinct().Order(StringComparer.Ordinal),
            Lists.Select(row => (string)row[1]!).Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_older_names_have_a_list() =>
        Assert.Equal(
            ConfigurationKeywords.Aliases.Select(pair => pair.Alias).Order(StringComparer.Ordinal),
            NamesBehind("Older names, which count as the present ones")
        );

    // The names in an item of the section, in order. An item goes on in the lines that are indented.
    private static List<string> NamesBehind(string head)
    {
        string[] section =
        [
            .. File.ReadLines(RepositoryFiles.Path("src/Darkraise/Remote/README.md"))
                .SkipWhile(line => line != Heading)
                .Skip(1)
                .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal)),
        ];
        int first = Array.FindIndex(section, line => line.StartsWith($"- **{head}:** ", StringComparison.Ordinal));
        Assert.True(first >= 0, $"The section {Heading} has no list '{head}'.");
        IEnumerable<string> others = section.Skip(first + 1).TakeWhile(line => line.StartsWith("  ", StringComparison.Ordinal));
        string text = string.Join(' ', others.Prepend(section[first]));

        // What stands between two backticks is a name.
        return [.. text.Split('`').Where((_, index) => index % 2 == 1).Order(StringComparer.Ordinal)];
    }
}
