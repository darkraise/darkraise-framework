using System.Net;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh.Configuration;

// A machine of a test's own, on which alice works. Its files, its variables and its DNS are tables, and its paths are those of
// Linux on every system the test runs on.
internal sealed class FakeMachine
{
    public const string UserFile = "/home/alice/.ssh/config";
    public const string SystemFile = "/etc/ssh/ssh_config";

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public FakeMachine(string userFile = "", string? systemFile = null)
    {
        Write(UserFile, userFile);
        if (systemFile is not null)
        {
            Write(SystemFile, systemFile);
        }

        Machine = new ConfigurationMachine
        {
            Home = "/home/alice",
            SystemDirectory = "/etc/ssh",
            LocalUser = "alice",
            LocalHost = "desk.example.net",
            UserId = "1000",
            IsWindows = false,
            SoftwareVersion = "Darkraise_1.2.3",
            Variable = name => Variables.GetValueOrDefault(name),
            VariableNames = () => [.. Variables.Keys],
            OpenFile = Open,
            ListDirectory = List,
            LocalAddresses = _ => Addresses,
            CanonicalName = LookUpAsync,
        };
    }

    public ConfigurationMachine Machine { get; set; }

    public RemoteLimits Limits { get; set; } = RemoteLimits.Default;

    public RecordingLogger Logger { get; } = new();

    public Dictionary<string, string> Variables { get; } = new(StringComparer.Ordinal);

    // What a name is an alias of, by the name as it is looked up. One without an entry does not resolve.
    public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);

    public IPAddress[] Addresses { get; set; } =
    [IPAddress.Loopback, IPAddress.Parse("10.1.2.3"), IPAddress.Parse("2001:db8:1::7")];

    // What was asked of the machine, in order.
    public List<string> LookedUp { get; } = [];

    public List<(string Path, bool IsGuarded)> Opened { get; } = [];

    public void Write(string path, string content) => _files[path] = Encoding.UTF8.GetBytes(content);

    public void Write(string path, byte[] content) => _files[path] = content;

    public void Delete(string path) => _files.Remove(path);

    public Task<SshHostConfiguration> EvaluateAsync(string host = "web") => EvaluateAsync(new SshConfigurationQuery(host));

    // On the caller's thread, for the way over the thread pool has tests of its own.
    public Task<SshHostConfiguration> EvaluateAsync(SshConfigurationQuery query) =>
        new SshConfiguration
        {
            Machine = Machine,
            Limits = Limits,
            Logger = Logger,
        }.EvaluateHereAsync(query, TestContext.Current.CancellationToken);

    // The message of the exception that the evaluation fails with.
    public async Task<string> FailAsync(string host = "web")
    {
        SshConfigurationException error = await Assert.ThrowsAsync<SshConfigurationException>(() => EvaluateAsync(host));
        Assert.False(error.IsTransient);
        Assert.Empty(error.Directives);
        return error.Message;
    }

    // Each line in effect as `Keyword argument|argument`.
    public static string[] Show(SshHostConfiguration configuration) => [.. configuration.Directives.Select(Show)];

    // Each line that is not applied, with a `!` in front where it must not be passed over.
    public static string[] ShowNotApplied(SshHostConfiguration configuration) =>
        [.. configuration.NotApplied.Select(one => (one.IsSecurityRelevant ? "!" : "") + Show(one.Directive))];

    // The arguments of an option in effect, one line after the other.
    public static string[] Values(SshHostConfiguration configuration, string keyword) =>
        [.. configuration.Directives.Where(one => one.Keyword == keyword).Select(one => string.Join('|', one.Arguments))];

    private static string Show(SshDirective directive) => $"{directive.Keyword} {string.Join('|', directive.Arguments)}";

    private MemoryStream? Open(string path, bool isGuarded)
    {
        Opened.Add((path, isGuarded));
        return _files.TryGetValue(path, out byte[]? content) ? new MemoryStream(content, writable: false) : null;
    }

    private string[] List(string directory) =>
        [
            .. _files
                .Keys.Where(path => path.StartsWith(directory, StringComparison.Ordinal))
                .Select(path => path[directory.Length..].Split('/')[0])
                .Distinct(),
        ];

    private Task<string?> LookUpAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LookedUp.Add(name);
        return Task.FromResult(Names.GetValueOrDefault(name));
    }
}
