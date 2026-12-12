using Darkraise.Data.Testing;
using Xunit;

namespace Darkraise.Tests.Data.Behaviour;

public sealed class DatabaseServersTests
{
    private const string P = "/x/servers.json";
    private const string NotAServersFile = P + ": not a servers file: ";

    private static readonly string Postgres = Entry("postgres-18", "postgres", "18", 49160);
    private static readonly string MySql = Entry("mysql-8.4", "mysql", "8.4", 49161);
    private static readonly string SqlServer = Entry("sqlserver-2022", "sqlserver", "2022", 49162);
    private static readonly string Valid = ServersFile(Postgres, MySql, SqlServer);
    private static readonly string[] Known = ["postgres-18", "mysql-8.4", "sqlserver-2022"];

    private static string Entry(string id, string provider, string version, int port) =>
        $$"""{"id": "{{id}}", "provider": "{{provider}}", "version": "{{version}}", "host": "127.0.0.1", "port": {{port}}, "user": "darkraise", "password": "Darkraise_test_1", "database": "darkraise_test"}""";

    private static string ServersFile(params string[] entries) => "[" + string.Join(", ", entries) + "]";

    private static string Unread(string path) => throw new InvalidOperationException($"{path} was read");

    [Fact]
    public void Reads_ca_and_roles()
    {
        const string roles = """
            {"scram": {"user": "darkraise_scram", "password": "s1"}, "password": {"user": "darkraise_password", "password": "p1"},
             "md5": {"user": "darkraise_md5", "password": "m1"}, "scram_nfkc": {"user": "darkraise_scram_nfkc", "password": "Pässwört_1"}}
            """;
        string withCa = Postgres[..^1] + $$""", "ca": "/x/servers.json.certs/ca.crt", "roles": {{roles}}}""";
        string nulls = MySql[..^1] + """, "ca": null, "roles": {}}""";
        string withCertificate = SqlServer[..^1] + """, "certificate": "/x/server.crt", "integrated": true}""";

        DatabaseAnnouncement announcement = DatabaseServers.Read(P, null, _ => ServersFile(withCa, nulls, withCertificate));

        Assert.Empty(announcement.Problems);
        DatabaseServer postgres = announcement.Servers[0];
        Assert.Equal("/x/servers.json.certs/ca.crt", postgres.Ca);
        Assert.Equal(["scram", "password", "md5", "scram_nfkc"], postgres.Roles.Keys);
        Assert.Equal(new DatabaseRole("darkraise_md5", "m1"), postgres.Roles["md5"]);
        Assert.Equal(new DatabaseRole("darkraise_scram_nfkc", "Pässwört_1"), postgres.Roles["scram_nfkc"]);
        foreach (DatabaseServer server in announcement.Servers.Skip(1))
        {
            Assert.Null(server.Ca);
            Assert.Empty(server.Roles);
        }
        foreach (DatabaseServer server in announcement.Servers.Take(2))
        {
            Assert.Null(server.Certificate);
            Assert.False(server.Integrated);
        }
        DatabaseServer sqlServer = announcement.Servers[2];
        Assert.Equal("/x/server.crt", sqlServer.Certificate);
        Assert.True(sqlServer.Integrated);

        foreach (
            (string entry, string problem) in new[]
            {
                (Postgres[..^1] + """, "ca": 3}""", "entry 0: ca is not a string or null"),
                (Postgres[..^1] + """, "roles": []}""", "entry 0: roles is not an object"),
                (Postgres[..^1] + """, "roles": {"md5": {"user": "u"}}}""", "entry 0: roles.md5 has no user and password"),
                (SqlServer[..^1] + """, "certificate": 3}""", "entry 0: certificate is not a string or null"),
                (SqlServer[..^1] + """, "integrated": "yes"}""", "entry 0: integrated is not a boolean"),
            }
        )
        {
            DatabaseAnnouncement bad = DatabaseServers.Read(P, null, _ => ServersFile(entry));
            Assert.Equal([NotAServersFile + problem], bad.Problems);
            Assert.Empty(bad.Servers);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", " ")]
    public void Neither_variable_set_is_not_announced(string? serversPath, string? require)
    {
        DatabaseAnnouncement announcement = DatabaseServers.Read(serversPath, require, Unread);

        Assert.False(announcement.Announced);
        Assert.Empty(announcement.Servers);
        Assert.Empty(announcement.Problems);
    }

    [Fact]
    public void A_listed_server_is_read_with_every_field()
    {
        DatabaseAnnouncement announcement = DatabaseServers.Read(P, null, _ => Valid);

        Assert.True(announcement.Announced);
        Assert.Empty(announcement.Problems);
        Assert.Equal(Known, announcement.Servers.Select(server => server.Id));
        Assert.Equal(
            new DatabaseServer(
                "postgres-18",
                "postgres",
                "18",
                "127.0.0.1",
                49160,
                "darkraise",
                "Darkraise_test_1",
                "darkraise_test"
            ),
            announcement.Servers[0]
        );
        Assert.Equal(
            new DatabaseServer(
                "sqlserver-2022",
                "sqlserver",
                "2022",
                "127.0.0.1",
                49162,
                "darkraise",
                "Darkraise_test_1",
                "darkraise_test"
            ),
            announcement.Servers[2]
        );
    }

    public static TheoryData<string, string?, string, string[]> BadFiles =>
        new()
        {
            { "missing file", null, P + ": cannot be read: gone", [] },
            { "not JSON", "{", NotAServersFile, [] },
            { "not an array", """{"id": 1}""", NotAServersFile, [] },
            {
                "entry without port",
                ServersFile(Postgres, MySql.Replace("\"port\": 49161, ", "")),
                NotAServersFile + "entry 1: port",
                []
            },
            { "port as text", ServersFile(Postgres.Replace("49160", "\"49160\"")), NotAServersFile + "entry 0: port", [] },
            { "port above 65535", ServersFile(Postgres.Replace("49160", "70000")), NotAServersFile + "entry 0: port", [] },
            { "port zero", ServersFile(Postgres, MySql.Replace("49161", "0")), NotAServersFile + "entry 1: port", [] },
            { "no entry", "[]", P + ": lists no server", [] },
            {
                "repeated id",
                ServersFile(Postgres, MySql, Postgres.Replace("49160", "5"), SqlServer),
                P + ": lists postgres-18 twice",
                Known
            },
            {
                "unknown provider",
                ServersFile(Postgres, MySql, SqlServer, Entry("oracle-23", "oracle", "23", 49163)),
                P + ": oracle-23 has the unknown provider oracle",
                Known
            },
        };

    // A problem ending in ": " or in a property name is the start of the line; the rest is the parser's own detail.
    [Theory]
    [MemberData(nameof(BadFiles))]
    public void A_bad_file_is_a_problem_and_never_a_skip(string row, string? text, string problem, string[] servers)
    {
        DatabaseAnnouncement announcement = DatabaseServers.Read(P, null, _ => text ?? throw new FileNotFoundException("gone"));

        Assert.True(announcement.Announced, row);
        string only = Assert.Single(announcement.Problems);
        if (problem.StartsWith(NotAServersFile, StringComparison.Ordinal))
            Assert.StartsWith(problem, only, StringComparison.Ordinal);
        else
            Assert.Equal(problem, only);
        Assert.Equal(servers, announcement.Servers.Select(server => server.Id));
        if (row == "repeated id")
            Assert.Equal(49160, announcement.Servers[0].Port);
    }

    [Fact]
    public void A_required_id_must_be_listed()
    {
        DatabaseAnnouncement listed = DatabaseServers.Read(P, "postgres-18, mysql-5.7,sqlserver-2019,,", _ => Valid);

        Assert.Equal(
            [
                "DARKRAISE_DATA_REQUIRE names mysql-5.7, which /x/servers.json does not list",
                "DARKRAISE_DATA_REQUIRE names sqlserver-2019, which /x/servers.json does not list",
            ],
            listed.Problems
        );
        Assert.Equal(Known, listed.Servers.Select(server => server.Id));

        DatabaseAnnouncement unset = DatabaseServers.Read(null, "postgres-18", Unread);

        Assert.True(unset.Announced);
        Assert.Empty(unset.Servers);
        Assert.Equal(["DARKRAISE_DATA_REQUIRE names postgres-18, but DARKRAISE_DATA_SERVERS is not set"], unset.Problems);
    }
}
