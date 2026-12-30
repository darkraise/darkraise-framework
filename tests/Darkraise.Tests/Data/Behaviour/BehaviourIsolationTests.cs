using System.Text.RegularExpressions;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

// Register row 12: a behaviour test leaves nothing behind on the server, so a second run on the same servers is clean.
public sealed partial class BehaviourIsolationTests
{
    [Fact]
    public void Postgres_tests_create_no_permanent_objects()
    {
        string folder = Path.Combine(RepositoryRoot(), "tests", "Darkraise.Data.Testing", "Behaviour", "Postgres");
        string[] files = Directory.GetFiles(folder, "*.cs");
        Assert.NotEmpty(files);

        Assert.Empty(files.SelectMany(file => Problems(Path.GetFileName(file), File.ReadAllText(file))));
    }

    [Fact]
    public void Orm_mysql_and_sqlserver_tests_change_nothing_server_wide()
    {
        string behaviour = Path.Combine(RepositoryRoot(), "tests", "Darkraise.Data.Testing", "Behaviour");
        string[] orm = Directory.GetFiles(Path.Combine(behaviour, "Orm"), "*.cs");
        string[] mysql = Directory.GetFiles(Path.Combine(behaviour, "MySql"), "*.cs");
        string[] sqlserver = Directory.GetFiles(Path.Combine(behaviour, "SqlServer"), "*.cs");
        Assert.NotEmpty(orm);
        Assert.NotEmpty(mysql);
        Assert.NotEmpty(sqlserver);

        string[] problems =
        [
            .. orm.SelectMany(file => Problems(Path.GetFileName(file), File.ReadAllText(file), Folder.Orm)),
            .. mysql.SelectMany(file => Problems(Path.GetFileName(file), File.ReadAllText(file), Folder.MySql)),
            .. sqlserver.SelectMany(file => Problems(Path.GetFileName(file), File.ReadAllText(file), Folder.SqlServer)),
        ];
        string[] unexcepted = [.. problems.Where(problem => !ScanExceptions.Keys.Any(key => Excepts(key, problem)))];
        Assert.Empty(unexcepted);
        string[] unused = [.. ScanExceptions.Keys.Where(key => !problems.Any(problem => Excepts(key, problem)))];
        Assert.Empty(unused);
    }

    [Fact]
    public void The_server_wide_scan_convicts_server_wide_statements()
    {
        Assert.Equal(["T.cs: Make SET GLOBAL"], Problems("T.cs", Method("SET GLOBAL x = 1"), Folder.MySql));
        Assert.Equal(["T.cs: Make SET PERSIST"], Problems("T.cs", Method("set persist max_connections = 10"), Folder.MySql));
        Assert.Equal(["T.cs: Make CREATE USER"], Problems("T.cs", Method("CREATE USER u"), Folder.MySql));
        Assert.Equal(["T.cs: Make CREATE DATABASE"], Problems("T.cs", Method("CREATE DATABASE {schema}", "drt_"), Folder.MySql));
        Assert.Equal(["T.cs: Make SET GLOBAL"], Problems("T.cs", Scoped("SET GLOBAL x = 1"), Folder.Orm));
        Assert.Equal(["T.cs: Make CREATE LOGIN"], Problems("T.cs", Scoped("CREATE LOGIN l WITH PASSWORD = 'x'"), Folder.Orm));
        Assert.Equal(["T.cs: Make ALTER LOGIN"], Problems("T.cs", Method("ALTER LOGIN l DISABLE"), Folder.SqlServer));
        Assert.Equal(
            ["T.cs: Make EXEC SP_CONFIGURE"],
            Problems("T.cs", Method("EXEC sp_configure 'user options', 2"), Folder.SqlServer)
        );
        Assert.Empty(Problems("T.cs", Method("CREATE TABLE items (id int)"), Folder.MySql));
        Assert.Empty(Problems("T.cs", Method("CREATE TABLE dbo.items (id int)"), Folder.SqlServer));
        Assert.Empty(
            Problems(
                "T.cs",
                """
                public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                {
                    string database = "drt_" + Hex();
                    await E($"CREATE DATABASE `{database}`");
                    try { await E($"CREATE TABLE `{database}`.items (id int)"); }
                    finally { await E($"DROP DATABASE IF EXISTS `{database}`"); }
                }
                """,
                Folder.MySql
            )
        );

        Assert.Empty(Problems("T.cs", Scoped("CREATE TABLE items (id int)"), Folder.Orm));
        Assert.Equal(
            ["T.cs: Make creates the permanent table items"],
            Problems("T.cs", Method("CREATE TABLE items (id int)"), Folder.Orm)
        );
    }

    [Fact]
    public void The_scan_convicts_permanent_objects()
    {
        Assert.Equal(["T.cs: Make creates the permanent table items"], Problems("T.cs", Method("CREATE TABLE items (id int)")));
        Assert.Equal(
            ["T.cs: Make creates the table {schema}.items without dropping its drt_ schema in a finally"],
            Problems("T.cs", Method("CREATE SCHEMA {schema}\"); E($\"CREATE TABLE {schema}.items (id int)", "drt_"))
        );
        Assert.Equal(["T.cs: CREATE ROLE"], Problems("T.cs", Method("CREATE ROLE x")));
        Assert.Equal(["T.cs: ALTER SYSTEM"], Problems("T.cs", Method("alter system set work_mem = '1MB'")));
        Assert.Equal(["T.cs: CREATE DATABASE"], Problems("T.cs", Method("CREATE DATABASE x")));
        Assert.Equal(["T.cs: CREATE UNLOGGED TABLE"], Problems("T.cs", Method("CREATE UNLOGGED TABLE t (id int)")));
        Assert.Equal(["T.cs: CREATE USER"], Problems("T.cs", Method("CREATE USER u")));
        Assert.Equal(["T.cs: CREATE SEQUENCE"], Problems("T.cs", Method("CREATE SEQUENCE s")));
        Assert.Equal(["T.cs: CREATE VIEW"], Problems("T.cs", Method("CREATE VIEW v AS SELECT 1")));
        Assert.Equal(
            ["T.cs: CREATE FUNCTION"],
            Problems("T.cs", Method("CREATE OR REPLACE FUNCTION f() RETURNS int AS 'SELECT 1' LANGUAGE sql"))
        );
        Assert.Equal(["T.cs: CREATE MATERIALIZED VIEW"], Problems("T.cs", Method("CREATE MATERIALIZED VIEW m AS SELECT 1")));
        Assert.Equal(["T.cs: CREATE VIEW"], Problems("T.cs", Method("CREATE OR REPLACE VIEW v AS SELECT 1")));
        Assert.Equal(["T.cs: CREATE TYPE"], Problems("T.cs", Method("CREATE TYPE {schema}.t AS (a int)", "drt_")));

        Assert.Equal(
            ["T.cs: CREATE VIEW"],
            Problems("T.cs", "private const string Create = \"CREATE VIEW v AS SELECT 1\";\n" + Method("SELECT 1"))
        );
        Assert.Empty(
            Problems("T.cs", "private const string Create = \"CREATE TEMP VIEW v AS SELECT 1\";\n" + Method("SELECT 1"))
        );

        Assert.Empty(Problems("T.cs", Method("CREATE TEMP TABLE drt_items (id int)")));
        Assert.Empty(Problems("T.cs", Scoped("CREATE FUNCTION {schema}.f() RETURNS int AS 'SELECT 1' LANGUAGE sql")));
        Assert.Equal(
            ["T.cs: CREATE FUNCTION"],
            Problems("T.cs", Method("CREATE FUNCTION {schema}.f() RETURNS int AS 'SELECT 1' LANGUAGE sql", "drt_"))
        );
        Assert.Empty(
            Problems(
                "T.cs",
                """
                public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                {
                    await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation);
                    await scope.ExecuteAsync($"CREATE TABLE {scope.Schema}.items (id int)", cancellation);
                }
                """
            )
        );
        Assert.Equal(
            ["T.cs: Make creates the table {scope.Schema}.items without dropping its drt_ schema in a finally"],
            Problems(
                "T.cs",
                """
                public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                {
                    SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation);
                    await scope.ExecuteAsync($"CREATE TABLE {scope.Schema}.items (id int)", cancellation);
                }
                """
            )
        );
        Assert.Empty(Problems("T.cs", Method("CREATE TEMPORARY TABLE drt_items (id int)")));
        Assert.Empty(Problems("T.cs", Method("CREATE TEMP VIEW v AS SELECT 1")));
        Assert.Empty(
            Problems(
                "T.cs",
                """
                public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                {
                    string schema = "drt_" + Hex();
                    await E($"CREATE SCHEMA {schema}");
                    try { await E($"CREATE TABLE {schema}.items (id int)"); }
                    finally { await E($"DROP SCHEMA {schema} CASCADE"); }
                }
                """
            )
        );
        Assert.Empty(
            Problems(
                "T.cs",
                """
                public static async Task Make(DatabaseServer server, CancellationToken cancellation)
                {
                    string schema = "drt_" + Hex();
                    await E($"CREATE SCHEMA {schema}");
                    try { await E($"CREATE OR REPLACE VIEW {schema}.v AS SELECT 1"); }
                    finally { await E($"DROP SCHEMA {schema} CASCADE"); }
                }
                """
            )
        );
    }

    private static string Method(string sql, string prefix = "") =>
        $$"""
            public static async Task Make(DatabaseServer server, CancellationToken cancellation)
            {
                string schema = "{{prefix}}" + Hex();
                await E($"{{sql}}");
            }
            """;

    private static string Scoped(string sql) =>
        $$"""
            public static async Task Make(DatabaseServer server, CancellationToken cancellation)
            {
                await using var scope = await ServerScope.OpenAsync(server, cancellation);
                await scope.ExecuteAsync($"{{sql}}", cancellation);
            }
            """;

    internal enum Folder
    {
        Postgres,
        Orm,
        MySql,
        SqlServer,
    }

    // The exceptions of the Orm, MySQL and SQL Server scans: a file, or a file and a method ("File.cs: Method"), and why it may do what it does.
    private static readonly Dictionary<string, string> ScanExceptions = new(StringComparer.Ordinal)
    {
        ["MySqlServerScope.cs"] = "the scope itself: it creates its drt_ database and drops it in DisposeAsync",
        ["SqlServerServerScope.cs"] =
            "the scope itself: it creates its drt_ schema, user and login and drops them in DisposeAsync",
        ["Connecting.cs: Mysql_connecting_init_connect_autocommit_is_overridden"] =
            "the driver's admin row sets init_connect and restores the saved value in finally",
        ["ResetProbe.cs: Mysql_reset_probe_preconditions"] =
            "proves the admin privilege by setting each global to its own value: nothing changes",
        ["Resetting.cs: Mysql_resetting_documented_carry_over"] =
            "passes its SET GLOBAL to WithGlobalsAsync, which restores the saved values in finally",
        ["Resetting.cs: RolesAsync"] = "passes its SET GLOBAL to WithGlobalsAsync, which restores the saved values in finally",
        ["Resetting.cs: CharacterSetsAsync"] =
            "passes its SET GLOBAL to WithGlobalsAsync, which restores the saved values in finally",
        ["Scripts.cs: <fields>"] = "a comment that names CREATE DATABASE",
        ["Scripts.cs: Sqlserver_scripts_all_or_nothing"] =
            "its CREATE DATABASE runs in a script's transaction, where the server refuses it (226)",
        ["SchemaCreation.cs: Sqlserver_schema_creation_managed_database"] =
            "counts the logged CREATE DATABASE, and sends none itself",
        ["SchemaCreation.cs: InManagedDatabaseAsync"] = "drops the row's drt_ database in finally, which takes SINGLE_USER first",
        ["Batches.cs: SetUserOptionsAsync"] = "its one caller sets the server's user options back in finally",
        ["Resetting.cs: WithGlobalsAsync"] = "saves each global, sets it, and restores the saved values in finally",
    };

    private static bool Excepts(string key, string problem) =>
        problem.StartsWith(key.EndsWith(".cs", StringComparison.Ordinal) ? key + ":" : key + " ", StringComparison.Ordinal);

    // One problem per object a file's behaviour methods would leave on the server. Behaviour/Postgres is judged by file
    // for server-wide statements, and its fields for an object a method could create from a constant; the other folders by
    // method, with MySQL's SET GLOBAL and SET PERSIST and SQL Server's sp_configure as well. The drivers' rows in
    // Behaviour/MySql and Behaviour/SqlServer create tables in the server's own test database and drop them in finally,
    // which the schema rule cannot judge, so there only server-wide statements are judged.
    internal static IReadOnlyList<string> Problems(string file, string source, Folder folder = Folder.Postgres)
    {
        List<string> problems = [];
        MatchCollection methods = MethodStart().Matches(source);
        int first = methods.Count > 0 ? methods[0].Index : source.Length;
        if (folder == Folder.Postgres)
        {
            foreach (Match forbidden in Forbidden().Matches(source))
                problems.Add($"{file}: {Statement(forbidden)}");
            foreach (Match created in CreateObject().Matches(source[..first]))
            {
                if (!created.Groups["temp"].Success && Kind(created) != "TABLE" && !Qualified(created))
                    problems.Add($"{file}: CREATE {Kind(created)}");
            }
        }
        else
        {
            problems.AddRange(ServerWideProblems(file, "<fields>", source[..first]));
            for (int i = 0; i < methods.Count; i++)
            {
                int end = i + 1 < methods.Count ? methods[i + 1].Index : source.Length;
                problems.AddRange(ServerWideProblems(file, methods[i].Groups["name"].Value, source[methods[i].Index..end]));
            }
        }
        if (folder is Folder.MySql or Folder.SqlServer)
            return problems;

        for (int i = 0; i < methods.Count; i++)
        {
            int end = i + 1 < methods.Count ? methods[i + 1].Index : source.Length;
            string body = source[methods[i].Index..end];
            string name = methods[i].Groups["name"].Value;
            // Everything a ServerScope's row creates lands in the scope's schema or database, which it drops.
            if (folder == Folder.Orm && InServerScope().IsMatch(body))
                continue;
            foreach (Match created in CreateObject().Matches(body))
            {
                if (created.Groups["temp"].Success)
                    continue;
                string target = created.Groups["target"].Value;
                bool qualified = Qualified(created);
                string kind = Kind(created);
                if (kind != "TABLE")
                {
                    // Dropped with its drt_ schema, like a table there.
                    if (!qualified || !DropsItsSchema(body))
                        problems.Add($"{file}: CREATE {kind}");
                }
                else if (!qualified)
                    problems.Add($"{file}: {name} creates the permanent table {target}");
                else if (!DropsItsSchema(body))
                    problems.Add($"{file}: {name} creates the table {target} without dropping its drt_ schema in a finally");
            }
        }

        return problems;
    }

    private static IEnumerable<string> ServerWideProblems(string file, string method, string body)
    {
        foreach (Match statement in ServerWide().Matches(body))
        {
            string text = Statement(statement);
            // A drt_ database the method drops in a finally, as a drt_ schema is (the leftover rule).
            if (text == "CREATE DATABASE" && DropsItsDatabase(body))
                continue;
            yield return $"{file}: {method} {text}";
        }
    }

    private static bool Qualified(Match created) => created.Groups["target"].Value.Contains('.', StringComparison.Ordinal);

    private static string Kind(Match created) => Regex.Replace(created.Groups["kind"].Value.ToUpperInvariant(), @"\s+", " ");

    private static string Statement(Match match) => Regex.Replace(match.Value.ToUpperInvariant(), @"\s+", " ");

    private static bool DropsItsDatabase(string body)
    {
        int @finally = body.LastIndexOf("finally", StringComparison.Ordinal);
        return body.Contains("\"drt_\"", StringComparison.Ordinal) && @finally >= 0 && DropDatabase().IsMatch(body[@finally..]);
    }

    // The method names its schema "drt_" + ..., creates it, and drops it with CASCADE in a finally block; or it takes its
    // schema from a SchemaScope or a ServerScope it disposes with await using, which names, creates and drops the schema
    // that way.
    private static bool DropsItsSchema(string body)
    {
        if (ScopedSchema().IsMatch(body) || InServerScope().IsMatch(body))
            return true;
        int @finally = body.LastIndexOf("finally", StringComparison.Ordinal);
        return body.Contains("\"drt_\"", StringComparison.Ordinal)
            && CreateSchema().IsMatch(body)
            && @finally >= 0
            && DropSchema().IsMatch(body[@finally..]);
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
    }

    [GeneratedRegex(
        @"\b(?:CREATE\s+(?:ROLE|USER|GROUP|DATABASE|TABLESPACE|EXTENSION|PUBLICATION|SUBSCRIPTION)|ALTER\s+(?:SYSTEM|ROLE|USER|DATABASE))\b",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Forbidden();

    [GeneratedRegex(
        @"\b(?:CREATE\s+(?:ROLE|USER|LOGIN|GROUP|DATABASE|TABLESPACE|EXTENSION|PUBLICATION|SUBSCRIPTION)|ALTER\s+(?:SYSTEM|ROLE|USER|LOGIN|DATABASE)|SET\s+(?:GLOBAL|PERSIST(?:_ONLY)?)|EXEC\s+sp_configure)\b",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex ServerWide();

    [GeneratedRegex(@"\bDROP\s+DATABASE\b", RegexOptions.IgnoreCase)]
    private static partial Regex DropDatabase();

    [GeneratedRegex(@"\bawait\s+using\s+(?:var|ServerScope)\s+\w+\s*=\s*await\s+ServerScope\.OpenAsync\(")]
    private static partial Regex InServerScope();

    [GeneratedRegex(@"static\s+(?:async\s+)?(?:Value)?Task(?:<[^>]*>)?\s+(?<name>\w+)\s*\(")]
    private static partial Regex MethodStart();

    // Indexes, triggers and rules are left out: they go with the table they belong to, which this judges.
    [GeneratedRegex(
        @"\bCREATE\s+(?:OR\s+REPLACE\s+)?(?<temp>TEMP(?:ORARY)?\s+)?(?<kind>UNLOGGED\s+TABLE|MATERIALIZED\s+VIEW|TABLE|SEQUENCE|VIEW|TYPE|DOMAIN|FUNCTION|PROCEDURE)\s+(?:IF\s+NOT\s+EXISTS\s+)?(?<target>[^\s(]+)",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex CreateObject();

    [GeneratedRegex(@"\bawait\s+using\s+SchemaScope\s+\w+\s*=\s*await\s+SchemaScope\.CreateAsync\(")]
    private static partial Regex ScopedSchema();

    [GeneratedRegex(@"\bCREATE\s+SCHEMA\b", RegexOptions.IgnoreCase)]
    private static partial Regex CreateSchema();

    [GeneratedRegex(@"\bDROP\s+SCHEMA\b[^""]*\bCASCADE\b", RegexOptions.IgnoreCase)]
    private static partial Regex DropSchema();
}
