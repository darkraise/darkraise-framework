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

        Assert.Empty(Problems("T.cs", Method("CREATE TEMP TABLE drt_items (id int)")));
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

    // One problem per object a file's behaviour methods would leave on the server.
    internal static IReadOnlyList<string> Problems(string file, string source)
    {
        List<string> problems = [];
        foreach (Match forbidden in Forbidden().Matches(source))
            problems.Add($"{file}: {Regex.Replace(forbidden.Value.ToUpperInvariant(), @"\s+", " ")}");

        MatchCollection methods = MethodStart().Matches(source);
        for (int i = 0; i < methods.Count; i++)
        {
            int end = i + 1 < methods.Count ? methods[i + 1].Index : source.Length;
            string body = source[methods[i].Index..end];
            string name = methods[i].Groups["name"].Value;
            foreach (Match created in CreateObject().Matches(body))
            {
                if (created.Groups["temp"].Success)
                    continue;
                string target = created.Groups["target"].Value;
                bool qualified = target.Contains('.', StringComparison.Ordinal);
                string kind = Regex.Replace(created.Groups["kind"].Value.ToUpperInvariant(), @"\s+", " ");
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

    // The method names its schema "drt_" + ..., creates it, and drops it with CASCADE in a finally block; or it takes its
    // schema from a SchemaScope it disposes with await using, which names, creates and drops the schema that way.
    private static bool DropsItsSchema(string body)
    {
        if (ScopedSchema().IsMatch(body))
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
