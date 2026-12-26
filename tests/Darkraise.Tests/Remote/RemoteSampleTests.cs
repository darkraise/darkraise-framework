using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Tests.Data.Aot;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Remote;

// darkraise-remote-sample without a server. What its scenarios do against one is checked in CI by tools/remote/sample.py.
public sealed class RemoteSampleTests
{
    private const string SampleProject = "samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj";
    private const string Password = "secret-x";
    private const string InnerReason = "--inner is not a host and a port, as in 127.0.0.1:22 or [::1]:22";

    // Windows takes two seconds to refuse a connection, and the scenarios try eleven times one after another.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(90);

    private static readonly string[] Names =
    [
        "known-host",
        "new-host",
        "refused-host-key",
        "password",
        "keyboard-interactive",
        "agent",
        "command",
        "shell",
        "sftp",
        "forward",
        "jump",
    ];

    // Built beside its own project through the ProjectReference.
    private static string SampleAssembly { get; } =
        Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            "samples/Darkraise.Remote.Sample/bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net10.0",
            "darkraise-remote-sample.dll"
        );

    [Fact]
    public void Parse_EveryOption_IsKept()
    {
        SampleArguments? arguments = SampleArguments.Parse(
            ["--inner", "[::1]:2200", "--known-hosts", "hosts", "--port", "2222", "--key", "key", "--user", "u", "--host", "h"],
            out string reason
        );

        Assert.Equal("", reason);
        Assert.Equal(
            new SampleArguments(new RemoteEndpoint("h", 2222), "u", "key", "hosts", new RemoteEndpoint("[::1]", 2200)),
            arguments
        );
    }

    [Fact]
    public void Parse_TheRequiredOptions_TakesTheDefaults()
    {
        SampleArguments? arguments = SampleArguments.Parse(["--host", "::1", "--user", "u", "--key", "key"], out string reason);

        Assert.Equal("", reason);
        Assert.Equal(
            new SampleArguments(
                new RemoteEndpoint("::1", 22),
                "u",
                "key",
                KnownHostsFile.DefaultPath,
                new RemoteEndpoint("127.0.0.1", 22)
            ),
            arguments
        );
    }

    // The words are split at single spaces, so two in a row have an empty value between them.
    [Theory]
    [InlineData("", "--host is missing")]
    [InlineData("--user u --key k", "--host is missing")]
    [InlineData("--host h --key k", "--user is missing")]
    [InlineData("--host h --user u", "--key is missing")]
    [InlineData("--host h --user u --key", "--key has no value")]
    [InlineData("--host  --user u --key k", "--host has no value")]
    [InlineData("--host h --user u --key k --known-hosts ", "--known-hosts has no value")]
    [InlineData("--host h --user u --key k --host h", "--host is there twice")]
    [InlineData("--host h --user u --key k --password secret-x", "argument 7 is not one of the options")]
    [InlineData("secret-x --host h --user u --key k", "argument 1 is not one of the options")]
    [InlineData("--Host h --user u --key k", "argument 1 is not one of the options")]
    [InlineData("--host u@h --user u --key k", "--host is not the name or the address of a host")]
    [InlineData("--host -h --user u --key k", "--host is not the name or the address of a host")]
    [InlineData("--host h:22 --user u --key k", "--host is not the name or the address of a host")]
    [InlineData("--host h --user u --key k --port 0", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --port 65536", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --port +22", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --port ssh", "--port is not a number from 1 to 65535")]
    [InlineData("--host h --user u --key k --inner h", InnerReason)]
    [InlineData("--host h --user u --key k --inner 22", InnerReason)]
    [InlineData("--host h --user u --key k --inner :22", InnerReason)]
    [InlineData("--host h --user u --key k --inner h:", InnerReason)]
    [InlineData("--host h --user u --key k --inner h:0", InnerReason)]
    [InlineData("--host h --user u --key k --inner ::1", InnerReason)]
    [InlineData("--host h --user u --key k --inner fe80::1:22", InnerReason)]
    [InlineData("--host h --user u --key k --inner [::1]", InnerReason)]
    public void Parse_AWrongCommandLine_SaysWhyAndRepeatsNoArgument(string commandLine, string expected)
    {
        string[] args = commandLine.Length == 0 ? [] : commandLine.Split(' ');

        SampleArguments? arguments = SampleArguments.Parse(args, out string reason);

        Assert.Null(arguments);
        Assert.Equal(expected, reason);
    }

    // A server that wrote the text could otherwise add a line to the report or drive the terminal.
    [Fact]
    public void ScenarioFailure_ShowsOneLineOfWhatWasRead()
    {
        var forged = new ScenarioFailure("output", "out\n", "\u001B[2Jok known-host\r\nok new-host\u2028\u0085");
        var longer = new ScenarioFailure("output", "", new string('x', 201));

        Assert.Equal(@"output: expected ""out\n"", read ""\u001B[2Jok known-host\r\nok new-host\u2028\u0085""", forged.Message);
        Assert.Equal($"output: expected \"\", read \"{new string('x', 200)}\u2026(+1 chars)\"", longer.Message);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("keyboard-interactive")]
    public async Task Scenario_WithoutAPassword_IsSkippedBeforeItConnects(string name)
    {
        // Nothing listens on port 1, and there is no such file.
        var server = new RemoteEndpoint("127.0.0.1", 1);
        var scenarios = new Scenarios(new SampleArguments(server, "u", "no-key", "no-hosts", server), password: null);
        (_, Func<CancellationToken, Task> runAsync) = Assert.Single(scenarios.All, scenario => scenario.Name == name);

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(() =>
            runAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("no password in DARKRAISE_REMOTE_SAMPLE_PASSWORD", skipped.Message);
    }

    [Fact]
    public async Task Run_WithAUsageError_ConnectsToNothing()
    {
        LimitedProgramResult result = await RunAsync(["--host", "127.0.0.1", "--user", "u"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("--key is missing", result.Error, StringComparison.Ordinal);
        Assert.Contains("usage: darkraise-remote-sample --host <name>", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_AgainstAClosedPort_ReportsEveryScenario()
    {
        // It has the port and does not listen, so nobody else gets the port and every connect is refused.
        using var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        closed.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        string port = ((IPEndPoint)closed.LocalEndPoint!).Port.ToString(CultureInfo.InvariantCulture);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-remote-sample-tests-");
        try
        {
            string keyFile = Path.Combine(folder.FullName, "key");
            string knownHosts = Path.Combine(folder.FullName, "known_hosts");
            using (ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                await File.WriteAllTextAsync(keyFile, key.ExportPkcs8PrivateKeyPem());
            }

            await File.WriteAllTextAsync(knownHosts, "");

            // On Windows the agent of the user who runs the tests would be asked if the variable were not set. The next three
            // are where the sample makes its temporary folders. The runtime would make a socket there, too, whose path may
            // be too long for one, and the last variable keeps it from that.
            LimitedProgramResult result = await RunAsync(
                ["--host", "127.0.0.1", "--port", port, "--user", "u", "--key", keyFile, "--known-hosts", knownHosts],
                (SampleArguments.PasswordVariable, Password),
                ("SSH_AUTH_SOCK", Path.Combine(folder.FullName, "no-agent")),
                ("TMPDIR", folder.FullName),
                ("TMP", folder.FullName),
                ("TEMP", folder.FullName),
                ("DOTNET_EnableDiagnostics", "0")
            );

            Assert.True(result.ExitCode == 1, result.Text);
            string output = Encoding.UTF8.GetString(result.Output).ReplaceLineEndings("\n");
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal([.. Names.Select(Report), "10 scenarios failed"], lines.Select(Start));
            Assert.Contains(
                lines,
                line => line.StartsWith("FAIL known-host: RemoteConnectionException: ", StringComparison.Ordinal)
            );
            Assert.DoesNotContain(Password, result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("   at ", result.Text, StringComparison.Ordinal);
            Assert.Equal("", result.Error);

            // Two scenarios made a known_hosts file of their own, and one of them wrote to it.
            Assert.Empty(Directory.GetFileSystemEntries(folder.FullName, "darkraise-remote-sample-*"));
            Assert.Equal("", await File.ReadAllTextAsync(knownHosts));
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        static string Report(string scenario) => scenario == "agent" ? "skip agent" : $"FAIL {scenario}";

        // What stands before the reason.
        static string Start(string line) => line.Split(": ")[0];
    }

    [Fact]
    public void Project_IsAPlainNativeAotHost()
    {
        string root = CallSiteCensus.RepositoryRoot();
        XDocument project = XDocument.Load(Path.Combine(root, SampleProject));

        Assert.Empty(project.Descendants("PackageReference"));
        XElement reference = Assert.Single(project.Descendants("ProjectReference"));
        Assert.Equal("../../src/Darkraise/Darkraise.csproj", (string?)reference.Attribute("Include"));
        Assert.Equal("true", Assert.Single(project.Descendants("PublishAot")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("IsAotCompatible")).Value);
        Assert.Equal("true", Assert.Single(project.Descendants("TreatWarningsAsErrors")).Value);
        Assert.Empty(ProjectGuard.SettingProblems("sample", project));

        XDocument solution = XDocument.Load(Path.Combine(root, "Darkraise Framework.slnx"));
        Assert.Contains(solution.Descendants("Project"), element => (string?)element.Attribute("Path") == SampleProject);
    }

    private static Task<LimitedProgramResult> RunAsync(string[] arguments, params (string Name, string? Value)[] environment) =>
        LimitedProgram.Require("dotnet", Limit).RunAsync([], [SampleAssembly, .. arguments], environment);
}
