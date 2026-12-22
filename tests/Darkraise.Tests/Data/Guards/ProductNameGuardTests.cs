namespace Darkraise.Tests.Data.Guards;

// A message written by a provider-neutral file must fit every provider: it takes its product wording from the provider.
public sealed class ProductNameGuardTests
{
    private static readonly string[] Products = ["PostgreSQL", "Postgres", "MySQL", "SQL Server", "SQLite"];

    private static readonly string[] ProviderFolders =
    [
        Path.Combine("Providers", "Postgres"),
        Path.Combine("Providers", "MySql"),
        Path.Combine("Providers", "SqlServer"),
        Path.Combine("Drivers", "Postgres"),
        Path.Combine("Drivers", "MySql"),
        Path.Combine("Drivers", "SqlServer"),
        Path.Combine("Providers", "Sqlite"),
        Path.Combine("Drivers", "Sqlite"),
    ];

    // By exact name: a *ContextOptionsBuilder.cs pattern would also take the neutral DbContextOptionsBuilder.cs.
    private static readonly string[] ProviderRootFiles =
    [
        "PostgresDbContextOptionsExtensions.cs",
        "PostgresContextOptionsBuilder.cs",
        "MySqlDbContextOptionsExtensions.cs",
        "MySqlContextOptionsBuilder.cs",
        "SqlServerDbContextOptionsExtensions.cs",
        "SqlServerContextOptionsBuilder.cs",
    ];

    [Fact]
    public void Neutral_files_name_no_database_product()
    {
        string folder = Path.Combine(RepositoryRoot(), "src", "Darkraise", "Data");
        Assert.True(Directory.Exists(folder), folder);

        List<string> faults = [];
        foreach (
            string path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        )
        {
            string relative = Path.GetRelativePath(folder, path);
            if (
                ProviderFolders.Any(provider =>
                    relative.StartsWith(provider + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                )
            )
                continue;
            if (Path.GetDirectoryName(relative) is "" && ProviderRootFiles.Contains(Path.GetFileName(relative)))
                continue;

            foreach (string literal in StringLiterals(File.ReadAllText(path)))
            {
                if (Products.Any(product => literal.Contains(product, StringComparison.Ordinal)))
                    faults.Add(relative + ": " + literal);
            }
        }

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    // The contents of every string literal outside comments: regular, verbatim, interpolated and raw.
    private static IEnumerable<string> StringLiterals(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                int end = text.IndexOf('\n', i);
                i = end < 0 ? text.Length : end;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
            }
            else if (c == '\'')
            {
                i = EndOfQuoted(text, i, '\'', verbatim: false);
            }
            else if (c == '"')
            {
                int quotes = 0;
                while (i + quotes < text.Length && text[i + quotes] == '"')
                    quotes++;
                if (quotes >= 3)
                {
                    string fence = new('"', quotes);
                    int end = text.IndexOf(fence, i + quotes, StringComparison.Ordinal);
                    int stop = end < 0 ? text.Length : end;
                    yield return text[(i + quotes)..stop];
                    i = end < 0 ? text.Length : end + quotes;
                }
                else
                {
                    bool verbatim = (i > 0 && text[i - 1] == '@') || (i > 1 && text[i - 2] == '@');
                    int end = EndOfQuoted(text, i, '"', verbatim);
                    yield return text[(i + 1)..Math.Max(i + 1, end - 1)];
                    i = end;
                }
            }
            else
            {
                i++;
            }
        }
    }

    // The position after the literal opened at `start`.
    private static int EndOfQuoted(string text, int start, char quote, bool verbatim)
    {
        int i = start + 1;
        while (i < text.Length)
        {
            if (!verbatim && text[i] == '\\')
                i += 2;
            else if (text[i] == quote && verbatim && i + 1 < text.Length && text[i + 1] == quote)
                i += 2;
            else if (text[i] == quote)
                return i + 1;
            else
                i++;
        }
        return text.Length;
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }
}
