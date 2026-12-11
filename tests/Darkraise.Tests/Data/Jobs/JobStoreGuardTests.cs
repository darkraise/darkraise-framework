using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Data.Jobs;

public sealed class JobStoreGuardTests
{
    private const string Store = "Jobs/Storage/Database/";
    private const string Purge = Store + "DatabaseJobStorage.Purge.cs";
    private const string Writes = Store + "DatabaseJobStorage.Writes.cs";

    private const string InAStrategy =
        "return owner.Database.CreateExecutionStrategy()\n    .ExecuteAsync(\n        async attempt =>\n        {\n"
        + "            // a) one context per attempt\n"
        + "            var transaction = await db\n                .Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, attempt)\n"
        + "                .ConfigureAwait(false);\n        },\n        cancellationToken\n    );";

    [Fact]
    public void Only_the_database_store_references_the_data_module()
    {
        List<(string Path, string Text)> sources = Sources("Jobs", "Data");

        Assert.Contains(sources, source => source.Path.StartsWith(Store, StringComparison.Ordinal));
        Assert.Contains(sources, source => source.Path.StartsWith("Jobs/Server/", StringComparison.Ordinal));
        Assert.Contains(sources, source => source.Path.StartsWith("Data/", StringComparison.Ordinal));
        Assert.Empty(ModuleCrossings(sources));
    }

    [Fact]
    public void Only_the_database_store_references_the_data_module_on_a_fixture()
    {
        Assert.Equal(
            ["Jobs/Server/X.cs"],
            ModuleCrossings([("Jobs/Server/X.cs", "using Darkraise.Data;\n\nnamespace Darkraise.Jobs.Server;")])
        );
        Assert.Equal(
            ["Jobs/JobsBuilder.cs"],
            ModuleCrossings([("Jobs/JobsBuilder.cs", "private Darkraise.Data.DbContext? _context;")])
        );
        Assert.Equal(["Data/Query/X.cs"], ModuleCrossings([("Data/Query/X.cs", "using Darkraise.Jobs.Storage;")]));
        Assert.Equal(
            ["Jobs/JobsBuilder.cs", "Jobs/Storage/X.cs", "Jobs/Server/Z.cs"],
            ModuleCrossings([
                ("Jobs/JobsBuilder.cs", "using Darkraise.Jobs.Storage.Database;\n\nnamespace Darkraise.Jobs;"),
                ("Jobs/Storage/X.cs", "namespace Darkraise.Jobs.Storage;\nprivate Database.JobStorageContext? _context;"),
                ("Jobs/Server/Z.cs", "using Storage.Database;"),
                ("Jobs/Server/W.cs", "private readonly IJobStorage _storage; // FileJobStorage or a database store"),
            ])
        );
        Assert.Empty(
            ModuleCrossings([
                (Store + "X.cs", "using Darkraise.Data;\n\nnamespace Darkraise.Jobs.Storage.Database;"),
                ("Jobs/Server/Y.cs", "using Darkraise.DataProvider;"),
                ("Data/Y.cs", "namespace Darkraise.Data;"),
            ])
        );
    }

    [Fact]
    public void The_store_uses_no_raw_sql()
    {
        List<(string Path, string Text)> sources = Sources("Jobs/Storage/Database");

        Assert.NotEmpty(sources);
        Assert.Empty(RawSqlUses(sources));
    }

    [Fact]
    public void The_store_uses_no_raw_sql_on_a_fixture()
    {
        Assert.Equal(
            [Store + "X.cs: ExecuteSqlRawAsync"],
            RawSqlUses([(Store + "X.cs", "await db.Database.ExecuteSqlRawAsync(\"DELETE FROM jobs\", cancellationToken);")])
        );
        Assert.Equal(
            [Store + "X.cs: FromSql", Store + "X.cs: SqlQueryRaw"],
            RawSqlUses([(Store + "X.cs", "db.Set<JobRow>().FromSql($\"SELECT 1\");\ndb.Database.SqlQueryRaw<int>(text);")])
        );
        Assert.Empty(
            RawSqlUses([
                (Store + "X.cs", "await query.ExecuteUpdateAsync(setters, cancellationToken);"),
                ("Data/DatabaseFacade.cs", "public Task<int> ExecuteSqlRawAsync(string sql)"),
            ])
        );
    }

    [Fact]
    public void Only_two_methods_begin_a_transaction()
    {
        List<(string Path, string Text)> sources = Sources("Jobs/Storage/Database");

        Assert.NotEmpty(sources);
        Assert.Empty(TransactionBreaks(sources));
    }

    [Fact]
    public void Only_two_methods_begin_a_transaction_on_a_fixture()
    {
        Assert.Empty(TransactionBreaks([(Purge, InAStrategy), (Writes, InAStrategy)]));
        Assert.Equal(
            [
                Store + "DatabaseJobStorage.Claims.cs: begins 1 transactions, expected 0",
                Store + "DatabaseJobStorage.Claims.cs: a transaction begins outside CreateExecutionStrategy().ExecuteAsync",
                Store + "DatabaseJobStorage.Claims.cs: a transaction does not pass IsolationLevel.ReadCommitted",
            ],
            TransactionBreaks([
                (Purge, InAStrategy),
                (Writes, InAStrategy),
                (Store + "DatabaseJobStorage.Claims.cs", "await db.Database.BeginTransactionAsync(cancellationToken);"),
            ])
        );
        Assert.Equal(
            [Purge + ": a transaction begins outside CreateExecutionStrategy().ExecuteAsync"],
            TransactionBreaks([
                (
                    Purge,
                    "await db.Database.CreateExecutionStrategy().ExecuteAsync(attempt => Work(attempt), token);\n"
                        + "await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);"
                ),
                (Writes, InAStrategy),
            ])
        );
        Assert.Equal(
            [Writes + ": begins 2 transactions, expected 1"],
            TransactionBreaks([(Purge, InAStrategy), (Writes, InAStrategy + "\n" + InAStrategy)])
        );
        Assert.Equal(
            [Purge + ": begins 0 transactions, expected 1", Writes + ": begins 0 transactions, expected 1"],
            TransactionBreaks([(Purge, "internal sealed partial class DatabaseJobStorage { }")])
        );
    }

    [Fact]
    public void Messages_and_log_lines_carry_no_value()
    {
        List<(string Path, string Text)> sources = Sources("Jobs/Storage/Database");

        Assert.NotEmpty(sources);
        Assert.Empty(ValueCarryingMessages(sources));
    }

    [Fact]
    public void Messages_and_log_lines_carry_no_value_on_a_fixture()
    {
        Assert.Equal(
            [Store + "X.cs: $\"job {job.Id} failed\" interpolates job.Id"],
            ValueCarryingMessages([(Store + "X.cs", "_logger?.Warning($\"job {job.Id} failed\");")])
        );
        Assert.Equal(
            [
                Store + "X.cs: $\"job {job.Id}\" interpolates job.Id",
                Store + "X.cs: $\"job {job.Id}\" interpolates job.Id",
                Store + "X.cs: LogLevel.Debug, \"Job tables created\" is not a fixed message",
                Store + "X.cs: $\"A batch stopped after {changed} rows were changed\" is logged with a second argument",
                Store + "X.cs: \"Job tables created\" is logged with a second argument",
                Store + "X.cs: Created is logged with a second argument",
            ],
            ValueCarryingMessages([
                (
                    Store + "X.cs",
                    "private const string Created = \"Job tables created\";\n"
                        + "_logger?.Trace($\"job {job.Id}\");\n"
                        + "_logger?.Critical($\"job {job.Id}\");\n"
                        + "_logger?.Log(LogLevel.Debug, \"Job tables created\");\n"
                        + "_logger?.Warning($\"A batch stopped after {changed} rows were changed\", exception);\n"
                        + "_logger?.Information(\"Job tables created\", exception);\n"
                        + "_logger?.Information(Created, exception);\n"
                        + "_logger?.Information(Created);"
                ),
            ])
        );
        Assert.Equal(
            [
                Store + "X.cs: \"The job is gone\" is not a message of the store",
                Store + "X.cs: $\"Replaced {changed} rows\" is not a message of the store",
                Store + "X.cs: exception.Message is not a fixed message",
                Store + "X.cs: \"Job tables created\" + id is not a fixed message",
                Store + "X.cs: Unknown is not a constant holding a message of the store",
                Store + "X.cs: Other is not a constant holding a message of the store",
            ],
            ValueCarryingMessages([
                (
                    Store + "X.cs",
                    "private const string Other = \"Another message\";\n"
                        + "throw new InvalidOperationException(\"The job is gone\");\n"
                        + "logger.Debug($\"Replaced {changed} rows\");\n"
                        + "_logger.Error(exception.Message);\n"
                        + "_logger?.Information(\"Job tables created\" + id);\n"
                        + "throw new JobStorageException(Unknown, inner);\n"
                        + "throw new System.InvalidOperationException(Other);"
                ),
            ])
        );
        Assert.Empty(
            ValueCarryingMessages([
                (
                    Store + "X.cs",
                    "private const string UpsertGaveUp =\n"
                        + "    \"The recurring job could not be stored: other writers inserted and deleted \"\n"
                        + "    + \"its row on three attempts.\";\n"
                        + "throw new InvalidOperationException(UpsertGaveUp, missing);\n"
                        + "throw new OperationCanceledException();\n"
                        + "_logger?.Information(\"Job tables created\");\n"
                        + "_logger?.Debug($\"A claim call gave up after {lost} lost races\");\n"
                        + "_logger?.Debug($\"Replaced {replaced} characters that the store's text columns cannot hold\");\n"
                        + "_logger?.Warning($\"A batch stopped after {changed} rows were changed\");"
                ),
                ("Jobs/Server/Y.cs", "_logger.Error($\"Job {job.Id} failed\");"),
            ])
        );
    }

    private static readonly Regex DataModule = new(@"\bDarkraise\.Data\b");

    // The store roots the data module, so a Jobs file that names the store, by its namespace or by a type of it,
    // references the data module as much as one that names Darkraise.Data.
    private static readonly Regex StoreReference = new(@"\bStorage\.Database\b|\bDatabaseJobStorage|\bJobStorageContext\b");
    private static readonly Regex JobsModule = new(@"\bDarkraise\.Jobs\b");
    private static readonly Regex RawSqlMember = new(@"\b(?:FromSql(?:Raw)?|SqlQuery(?:Raw)?|ExecuteSql(?:Raw)?Async)\b");
    private static readonly Regex Begin = new(@"\bBeginTransactionAsync\b");
    private static readonly Regex ReadCommittedBegin = new(@"\GBeginTransactionAsync\s*\(\s*IsolationLevel\.ReadCommitted\b");
    private static readonly Regex StrategyCall = new(@"\bCreateExecutionStrategy\(\)\s*\.ExecuteAsync\s*\(");
    private static readonly Regex MessageSite = new(
        @"\bthrow\s+new\s+[\w.]*Exception\s*\(|\.(?:Log|Trace|Debug|Information|Warning|Error|Critical)\s*\("
    );
    private static readonly Regex ConstantDeclaration = new(@"\bconst\s+string\s+(?<name>\w+)\s*=\s*");
    private static readonly Regex ConstantArgument = new(@"\G(?<name>[A-Za-z_]\w*)\s*(?<end>[,)])");

    private static readonly string[] FixedMessages =
    [
        "The job tables in this database lack the ClaimId and HeartbeatAt columns, so DatabaseJobStorage did not create "
            + "them (Darkraise.Jobs.EFCore creates tables of the same names). Set DatabaseJobStorageOptions.TablePrefix or "
            + "Schema to give this store its own tables.",
        "The recurring job could not be stored: other writers inserted and deleted its row on three attempts.",
        "Job tables created",
    ];

    private static readonly string[] CountedMessages =
    [
        "A claim call gave up after {n} lost races",
        "Replaced {n} characters that the store's text columns cannot hold",
        "A batch stopped after {n} rows were changed",
    ];

    private static readonly string[] Counts = ["changed", "replaced", "lost"];

    internal static IReadOnlyList<string> ModuleCrossings(IEnumerable<(string Path, string Text)> sources) =>
        [
            .. sources
                .Where(source =>
                    source.Path.StartsWith("Jobs/", StringComparison.Ordinal) && !InTheStore(source.Path)
                        ? DataModule.IsMatch(source.Text) || StoreReference.IsMatch(source.Text)
                        : source.Path.StartsWith("Data/", StringComparison.Ordinal) && JobsModule.IsMatch(source.Text)
                )
                .Select(source => source.Path),
        ];

    internal static IReadOnlyList<string> RawSqlUses(IEnumerable<(string Path, string Text)> sources) =>
        [
            .. sources
                .Where(source => InTheStore(source.Path))
                .SelectMany(source => RawSqlMember.Matches(source.Text).Select(match => $"{source.Path}: {match.Value}")),
        ];

    internal static IReadOnlyList<string> TransactionBreaks(IEnumerable<(string Path, string Text)> sources)
    {
        string[] holders = [Purge, Writes];
        List<(string Path, string Text)> store = [.. sources.Where(source => InTheStore(source.Path))];
        string[] missing = [.. holders.Where(holder => store.All(source => source.Path != holder))];
        store.AddRange(missing.Select(holder => (holder, "")));

        List<string> problems = [];
        foreach ((string path, string text) in store)
        {
            MatchCollection begins = Begin.Matches(text);
            int expected = holders.Contains(path) ? 1 : 0;
            if (begins.Count != expected)
                problems.Add($"{path}: begins {begins.Count} transactions, expected {expected}");

            List<(int Open, int Close)> strategies =
            [
                .. StrategyCall
                    .Matches(text)
                    .Select(call => (call.Index, ClosingParenthesis(text, call.Index + call.Length - 1))),
            ];
            foreach (Match begin in begins)
            {
                if (!strategies.Any(call => call.Open < begin.Index && begin.Index < call.Close))
                    problems.Add($"{path}: a transaction begins outside CreateExecutionStrategy().ExecuteAsync");
                if (!ReadCommittedBegin.IsMatch(text, begin.Index))
                    problems.Add($"{path}: a transaction does not pass IsolationLevel.ReadCommitted");
            }
        }
        return problems;
    }

    internal static IReadOnlyList<string> ValueCarryingMessages(IEnumerable<(string Path, string Text)> sources)
    {
        List<(string Path, string Text)> store = [.. sources.Where(source => InTheStore(source.Path))];
        ILookup<string, string?> constants = store
            .SelectMany(source =>
                ConstantDeclaration
                    .Matches(source.Text)
                    .Select(declaration =>
                        (
                            Name: declaration.Groups["name"].Value,
                            Value: ConstantValue(source.Text, declaration.Index + declaration.Length)
                        )
                    )
            )
            .ToLookup(constant => constant.Name, constant => constant.Value);

        List<string> problems = [];
        foreach ((string path, string text) in store)
        {
            foreach (Match site in MessageSite.Matches(text))
            {
                bool thrown = site.Value.StartsWith("throw", StringComparison.Ordinal);
                string? problem = MessageProblem(text, site.Index + site.Length - 1, constants, thrown);
                if (problem is not null)
                    problems.Add($"{path}: {problem}");
            }
        }
        return problems;
    }

    private static bool InTheStore(string path) => path.StartsWith(Store, StringComparison.Ordinal);

    // What is wrong with the call whose opening parenthesis is at open, or null: a message is a literal of the lists
    // above, an interpolated one whose holes are counts, or a constant holding a literal. An exception keeps its inner
    // exception as a second argument; a log call has none, because the logger writes an exception's own message.
    private static string? MessageProblem(string text, int open, ILookup<string, string?> constants, bool thrown)
    {
        const string second = "is logged with a second argument";
        int start = SkipWhitespace(text, open + 1);
        if (start >= text.Length || text[start] == ')')
            return null;

        Match constant = ConstantArgument.Match(text, start);
        if (constant.Success)
        {
            string name = constant.Groups["name"].Value;
            string?[] values = [.. constants[name]];
            if (values.Length == 0 || !values.All(value => value is not null && FixedMessages.Contains(value)))
                return $"{name} is not a constant holding a message of the store";
            return !thrown && constant.Groups["end"].Value == "," ? $"{name} {second}" : null;
        }

        int index = start;
        List<string> holes = [];
        string? message = Concatenation(text, ref index, holes);
        if (message is null || index >= text.Length || text[index] is not (',' or ')'))
        {
            int close = ClosingParenthesis(text, open);
            return $"{text[start..(close < 0 ? text.Length : close)].Trim()} is not a fixed message";
        }

        string written = text[start..index].TrimEnd();
        string? carried = holes.Find(hole => !Counts.Contains(hole));
        if (carried is not null)
            return $"{written} interpolates {carried}";
        if (!(holes.Count == 0 ? FixedMessages : CountedMessages).Contains(message))
            return $"{written} is not a message of the store";
        return !thrown && text[index] == ',' ? $"{written} {second}" : null;
    }

    private static string? ConstantValue(string text, int index)
    {
        List<string> holes = [];
        string? value = Concatenation(text, ref index, holes);
        return holes.Count == 0 && index < text.Length && text[index] == ';' ? value : null;
    }

    // The string literals joined by + at index, each interpolation hole written as {n} and index left at what follows
    // them; null when anything but a literal is part of the expression.
    private static string? Concatenation(string text, ref int index, List<string> holes)
    {
        StringBuilder value = new();
        while (true)
        {
            string? part = Literal(text, ref index, holes);
            if (part is null)
                return null;
            value.Append(part);
            index = SkipWhitespace(text, index);
            if (index >= text.Length || text[index] != '+')
                return value.ToString();
            index = SkipWhitespace(text, index + 1);
        }
    }

    // The content of the string literal that starts at index, escapes as written, and index moved behind it; null when
    // no literal starts there. A hole that holds a brace ends early and so is never one of the count names.
    private static string? Literal(string text, ref int index, List<string> holes)
    {
        int at = index;
        bool interpolated = false;
        bool verbatim = false;
        for (; at < text.Length && text[at] is '$' or '@'; at++)
        {
            interpolated |= text[at] == '$';
            verbatim |= text[at] == '@';
        }
        if (at >= text.Length || text[at] != '"')
            return null;

        StringBuilder value = new();
        for (at++; at < text.Length; at++)
        {
            char current = text[at];
            bool doubled = at + 1 < text.Length && text[at + 1] == current;
            if (current == '"' && !(verbatim && doubled))
            {
                index = at + 1;
                return value.ToString();
            }
            if (current == '{' && interpolated && !doubled)
            {
                int close = text.IndexOf('}', at);
                if (close < 0)
                    return null;
                holes.Add(text[(at + 1)..close].Trim());
                value.Append("{n}");
                at = close;
                continue;
            }

            value.Append(current);
            bool escaped = current == '\\' ? !verbatim : doubled && (current == '"' || (interpolated && current is '{' or '}'));
            if (escaped && at + 1 < text.Length)
                value.Append(text[++at]);
        }
        return null;
    }

    private static int ClosingParenthesis(string text, int open)
    {
        int depth = 0;
        for (int at = open; at < text.Length; at++)
        {
            char current = text[at];
            if (current == '/' && at + 1 < text.Length && text[at + 1] == '/')
            {
                at = text.IndexOf('\n', at);
                if (at < 0)
                    return -1;
                continue;
            }
            if (current is '"' or '$' or '@')
            {
                int end = at;
                if (Literal(text, ref end, []) is not null)
                {
                    at = end - 1;
                    continue;
                }
            }
            if (current == '\'' && at + 2 < text.Length)
            {
                at = text[at + 1] == '\\' ? text.IndexOf('\'', at + 3) : at + 2;
                if (at < 0)
                    return -1;
                continue;
            }

            if (current == '(')
                depth++;
            else if (current == ')' && --depth == 0)
                return at;
        }
        return -1;
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    private static List<(string Path, string Text)> Sources(params string[] folders)
    {
        string core = Path.Combine(CallSiteCensus.RepositoryRoot(), "src", "Darkraise");
        List<(string Path, string Text)> sources = [];
        foreach (string folder in folders)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(core, folder), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(core, file).Replace(Path.DirectorySeparatorChar, '/');
                if (relative.Split('/').Any(part => part is "bin" or "obj"))
                    continue;
                sources.Add((relative, File.ReadAllText(file)));
            }
        }
        return sources;
    }
}
