using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Servers;

public class RemoteServersTests
{
    private const string ServersPath = "/run/remote-servers.json";
    private const string KeyA = "/run/remote-servers.json.keys/client_ed25519";
    private const string HostKeys = """["ssh-ed25519 AAAA1", "ecdsa-sha2-nistp256 AAAA2", "rsa-sha2-512 AAAA3"]""";

    public static TheoryData<string> BrokenAnnouncements =>
        [
            "missing file",
            "unreadable file",
            "not JSON",
            "no server",
            "an id twice",
            "unknown software",
            "unknown profile",
            "a profile in capitals",
            "a profile that is no text",
            "port 0",
            "port 65536",
            "missing key file",
            "missing field",
            "required id not listed",
            "required id with no file",
            "a blank path",
            "an empty host key",
        ];

    [Fact]
    public void Nothing_announced_is_not_a_problem()
    {
        foreach (string? value in new[] { null, "" })
        {
            RemoteAnnouncement announcement = RemoteServers.Read(value, value, Unreadable, _ => false);
            Assert.False(announcement.Announced);
            Assert.Empty(announcement.Servers);
            Assert.Empty(announcement.Problems);
        }
    }

    [Fact]
    public void A_good_file_lists_its_servers()
    {
        string text =
            $"[{Entry("openssh-10.6", "openssh", "10.6p2", 49180)}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182)}]";
        RemoteAnnouncement announcement = Read(text, null);

        Assert.True(announcement.Announced);
        Assert.Empty(announcement.Problems);
        Assert.Equal(2, announcement.Servers.Count);
        RemoteServer first = announcement.Servers[0];
        Assert.Equal("openssh-10.6", first.Id);
        Assert.Equal("openssh", first.Software);
        Assert.Equal("10.6p2", first.Version);
        Assert.Equal("127.0.0.1", first.Endpoint.Host);
        Assert.Equal(49180, first.Endpoint.Port);
        Assert.Equal("darkraise", first.User);
        Assert.Equal("throwaway", first.Password);
        Assert.Equal(KeyA, first.KeyFile);
        Assert.Equal(["ssh-ed25519 AAAA1", "ecdsa-sha2-nistp256 AAAA2", "rsa-sha2-512 AAAA3"], first.HostKeys);
        RemoteServer second = announcement.Servers[1];
        Assert.Equal("dropbear-2026.94", second.Id);
        Assert.Equal(49182, second.Endpoint.Port);
        Assert.Equal(3, second.HostKeys.Count);
    }

    // An entry that does not name a profile is of a server of today.
    [Theory]
    [InlineData(null, false)]
    [InlineData("\"modern\"", false)]
    [InlineData("\"legacy\"", true)]
    public void The_profile_decides_with_which_algorithms_a_test_connects(string? profile, bool isLegacy)
    {
        RemoteAnnouncement announcement = Read(
            $"[{Entry("dropbear-2013.60", "dropbear", "2013.60", 49183, profile: profile)}]",
            null
        );

        Assert.Empty(announcement.Problems);
        RemoteServer server = Assert.Single(announcement.Servers);
        Assert.Equal(isLegacy, server.IsLegacy);
        Assert.Same(isLegacy ? SshAlgorithms.Legacy : SshAlgorithms.Modern, server.ConnectOptions().Algorithms);
    }

    [Theory]
    [MemberData(nameof(BrokenAnnouncements))]
    public void Each_broken_announcement_is_a_problem(string name)
    {
        string good = Entry("openssh-10.6", "openssh", "10.6p2", 49180);
        string other = Entry("dropbear-2026.94", "dropbear", "2026.94", 49182);
        (RemoteAnnouncement announcement, string[] expected, string[] servers) = name switch
        {
            "missing file" => (Read(null, null, exists: false), new[] { ServersPath, "does not exist" }, Array.Empty<string>()),
            "unreadable file" => (Read(null, null), [ServersPath, "cannot be read"], []),
            "not JSON" => (Read("{", null), [ServersPath, "not a servers file"], []),
            "no server" => (Read("[]", null), [ServersPath, "lists no server"], []),
            "an id twice" => (
                Read($"[{good}, {good}, {other}]", null),
                ["openssh-10.6", "twice"],
                ["openssh-10.6", "dropbear-2026.94"]
            ),
            "unknown software" => (
                Read($"[{good}, {Entry("putty-0.81", "putty", "0.81", 49183)}]", null),
                ["putty-0.81", "putty"],
                ["openssh-10.6"]
            ),
            "unknown profile" => (
                Read($"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182, profile: "\"ancient\"")}]", null),
                ["dropbear-2026.94", "profile", "ancient"],
                ["openssh-10.6"]
            ),
            "a profile in capitals" => (
                Read($"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182, profile: "\"LEGACY\"")}]", null),
                ["dropbear-2026.94", "profile", "LEGACY"],
                ["openssh-10.6"]
            ),
            "a profile that is no text" => (
                Read($"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182, profile: "true")}]", null),
                ["dropbear-2026.94", "profile", "true"],
                ["openssh-10.6"]
            ),
            "port 0" => (
                Read($"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 0)}]", null),
                ["dropbear-2026.94", "port"],
                ["openssh-10.6"]
            ),
            "port 65536" => (
                Read($"[{Entry("openssh-10.6", "openssh", "10.6p2", 65536)}, {other}]", null),
                ["openssh-10.6", "port"],
                ["dropbear-2026.94"]
            ),
            "missing key file" => (
                Read($"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182, keyFile: "/nowhere/key")}]", null),
                ["dropbear-2026.94", "/nowhere/key"],
                ["openssh-10.6"]
            ),
            "missing field" => (
                Read(
                    $"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182).Replace("\"user\": \"darkraise\", ", "", StringComparison.Ordinal)}]",
                    null
                ),
                ["dropbear-2026.94", "user"],
                ["openssh-10.6"]
            ),
            "required id not listed" => (
                Read($"[{good}]", "openssh-10.6, openssh-8.9"),
                ["openssh-8.9", ServersPath],
                ["openssh-10.6"]
            ),
            "required id with no file" => (
                RemoteServers.Read(null, "openssh-8.9", Unreadable, _ => false),
                ["openssh-8.9", RemoteServers.ServersVariable],
                []
            ),
            "a blank path" => (RemoteServers.Read(" ", null, Unreadable, _ => false), ["does not exist"], []),
            "an empty host key" => (
                Read(
                    $"[{good}, {Entry("dropbear-2026.94", "dropbear", "2026.94", 49182).Replace(HostKeys, "[\"\"]", StringComparison.Ordinal)}]",
                    null
                ),
                ["dropbear-2026.94", "hostKeys"],
                ["openssh-10.6"]
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        Assert.True(announcement.Announced);
        string problem = Assert.Single(announcement.Problems);
        foreach (string fragment in expected)
            Assert.Contains(fragment, problem, StringComparison.Ordinal);
        Assert.Equal(servers, announcement.Servers.Select(server => server.Id));
    }

    // profile: the value as it stands in the file, or null for an entry without the field.
    private static string Entry(
        string id,
        string software,
        string version,
        int port,
        string keyFile = KeyA,
        string? profile = null
    )
    {
        string field = profile is null ? "" : $"\"profile\": {profile}, ";
        return $$"""{"id": "{{id}}", "software": "{{software}}", "version": "{{version}}", {{field}}"host": "127.0.0.1", "port": {{port}}, "user": "darkraise", "password": "throwaway", "keyFile": "{{keyFile}}", "hostKeys": {{HostKeys}}}""";
    }

    // text null: the file exists but reading it fails.
    private static RemoteAnnouncement Read(string? text, string? require, bool exists = true) =>
        RemoteServers.Read(
            ServersPath,
            require,
            path => path == ServersPath && text is not null ? text : throw new IOException($"{path} is locked"),
            path => (path == ServersPath && exists) || path == KeyA
        );

    private static string? Unreadable(string path) => throw new IOException($"{path} must not be read");
}
