using System.Text.RegularExpressions;
using Darkraise.Data.Testing;

namespace Darkraise.Tests.Data.Behaviour;

// A neutral row names every provider where they differ (ServerScope.By, ProviderChoice.By): a two-way branch would send
// the next provider silently down the wrong arm.
public sealed partial class ProviderChoiceGuardTests
{
    private static readonly string[] Folders = ["Behaviour/Orm", "Query", "Jobs", "Model"];

    [Fact]
    public void Neutral_rows_hold_no_two_way_provider_branch()
    {
        string root = Path.Combine(RepositoryRoot(), "tests", "Darkraise.Data.Testing");
        string[] files =
        [
            .. Folders.SelectMany(folder => Directory.GetFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories)),
        ];
        Assert.NotEmpty(files);

        Assert.Empty(
            files.SelectMany(file => Branch().Matches(File.ReadAllText(file)).Select(m => $"{Path.GetFileName(file)}: {m.Value}"))
        );
    }

    [Theory]
    [InlineData("if (scope.Provider == \"mysql\")", true)]
    [InlineData("if (scope.Provider != \"mysql\")", true)]
    [InlineData("scope.Provider is \"mysql\" or \"postgres\"", true)]
    [InlineData("scope.Provider.Equals(\"mysql\")", true)]
    [InlineData("Options.Provider?.ProductName == \"MySQL\"", true)]
    [InlineData("if (scope is PostgresServerScope postgres)", true)]
    [InlineData("((PostgresServerScope)Scope).Schema", false)]
    [InlineData("scope.By(postgres: 1, mysql: 0, sqlserver: 0)", false)]
    public void The_scan_convicts_a_branch(string text, bool branch) => Assert.Equal(branch, Branch().IsMatch(text));

    [Fact]
    public void Pending_rows_are_neutral_rows_named_once()
    {
        string[] neutral =
        [
            .. BehaviourSuite
                .All.Where(t => t.Providers.Contains("postgres") && t.Providers.Contains("mysql"))
                .Select(t => t.Name),
        ];

        Assert.Empty(SqlServerPending.Names.Except(neutral));
        Assert.Equal(SqlServerPending.Names.Distinct().Count(), SqlServerPending.Names.Count);
        Assert.All(
            BehaviourSuite.All.Where(t => neutral.Contains(t.Name) && !SqlServerPending.Names.Contains(t.Name)),
            t => Assert.Contains("sqlserver", t.Providers)
        );
    }

    [GeneratedRegex(
        @"(Provider|ProductName)\s*(==|!=|is\b|\.Equals\()\s*(not\s+)?""|\bis\s+(not\s+)?(Postgres|MySql|SqlServer)ServerScope\b",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex Branch();

    private static string RepositoryRoot()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Darkraise Framework.slnx")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
