using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Darkraise.Tests.Data.Aot;
using Darkraise.Tests.Testing.Census;

namespace Darkraise.Tests.Remote;

// darkraise-remote-sample as a program, without a server. Its arguments and its scenarios are tested in the process, against the
// scripted server, in tests/Darkraise.Core.Tests/Remote/Sample, and the native program against real ones by tools/remote/sample.py.
public sealed class RemoteSampleTests
{
    private const string SampleProject = "samples/Darkraise.Remote.Sample/Darkraise.Remote.Sample.csproj";
    private const string Password = "secret-x";
    private const string PasswordVariable = "DARKRAISE_REMOTE_SAMPLE_PASSWORD";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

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
        "ssh-config",
        "reconnect",
    ];

    // Built beside its own project through the ProjectReference.
    private static string SampleAssembly { get; } =
        Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            "samples/Darkraise.Remote.Sample/bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net11.0",
            "darkraise-remote-sample.dll"
        );

    [Fact]
    public async Task Run_WithAUsageError_ConnectsToNothing()
    {
        LimitedProgramResult result = await RunAsync(["check", "--host", "127.0.0.1", "--user", "u"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.Output);
        Assert.Contains("--key is missing", result.Error, StringComparison.Ordinal);
        Assert.Contains("usage: darkraise-remote-sample check --host <name>", result.Error, StringComparison.Ordinal);
        Assert.Contains("darkraise-remote-sample connect <host>", result.Error, StringComparison.Ordinal);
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
                ["check", "--host", "127.0.0.1", "--port", port, "--user", "u", "--key", keyFile, "--known-hosts", knownHosts],
                (PasswordVariable, Password),
                ("SSH_AUTH_SOCK", Path.Combine(folder.FullName, "no-agent")),
                ("TMPDIR", folder.FullName),
                ("TMP", folder.FullName),
                ("TEMP", folder.FullName),
                ("DOTNET_EnableDiagnostics", "0")
            );

            Assert.True(result.ExitCode == 1, result.Text);
            string output = Encoding.UTF8.GetString(result.Output).ReplaceLineEndings("\n");
            string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal([.. Names.Select(Report), "1 scenarios failed"], lines.Select(Start));
            Assert.Contains(
                lines,
                line => line.StartsWith("FAIL known-host: RemoteConnectionException: ", StringComparison.Ordinal)
            );
            Assert.DoesNotContain(Password, result.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("   at ", result.Text, StringComparison.Ordinal);
            Assert.Equal("", result.Error);

            // The others would only try the same key and the same password again.
            Assert.All(lines[1..^1], line => Assert.EndsWith(": known-host failed", line, StringComparison.Ordinal));
            Assert.Empty(Directory.GetFileSystemEntries(folder.FullName, "darkraise-remote-sample-*"));
            Assert.Equal("", await File.ReadAllTextAsync(knownHosts));
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        static string Report(string scenario) => scenario == Names[0] ? $"FAIL {scenario}" : $"skip {scenario}";

        // What stands before the reason.
        static string Start(string line) => line.Split(": ")[0];
    }

    // Ctrl+C as the program itself gets it. The server says nothing, so the first scenario is under way when the signal comes. One
    // signal alone, to the program and not to `timeout`, which would pass it on twice, and the second one ends it at once. Where perl
    // has become the program there is no parent, and the name of the folder in its command line finds it.
    [Fact]
    public async Task Run_CheckThatGetsCtrlC_EndsItsScenarioAndSaysSo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows sends Ctrl+C to a whole console alone.");
        LimitedProgram sender = LimitedProgram.Require("pkill");
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        string port = ((IPEndPoint)server.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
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
            await LimitedProgram
                .Require("dotnet", Limit)
                .RunBesideAsync(
                    [
                        SampleAssembly,
                        "check",
                        "--host",
                        "127.0.0.1",
                        "--port",
                        port,
                        "--user",
                        "u",
                        "--key",
                        keyFile,
                        "--known-hosts",
                        knownHosts,
                    ],
                    async process =>
                    {
                        Task<string> output = process.StandardOutput.ReadToEndAsync();
                        Task<string> error = process.StandardError.ReadToEndAsync();
                        using Socket client = await server
                            .AcceptSocketAsync(TestContext.Current.CancellationToken)
                            .AsTask()
                            .WaitAsync(Limit);
                        string id = process.Id.ToString(CultureInfo.InvariantCulture);
                        string[] program = LimitedProgram.StaysParent ? ["-P", id] : ["-f", folder.Name];

                        LimitedProgramResult sent = await sender.RunAsync([], ["-INT", .. program]);

                        Assert.True(sent.ExitCode == 0, sent.Text);
                        await process.WaitForExitAsync().WaitAsync(Limit);
                        string text = await output + await error;
                        Assert.True(process.ExitCode == 1, text);
                        Assert.Equal("FAIL known-host: it was cancelled\ncancelled\n", text);
                    }
                );
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // With the real terminal of the program, whose input is redirected here.
    [Fact]
    public async Task Run_ConnectToAClosedPort_SaysSoAndEndsAsSshDoes()
    {
        using var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        closed.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        string port = ((IPEndPoint)closed.LocalEndPoint!).Port.ToString(CultureInfo.InvariantCulture);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-remote-sample-tests-");
        try
        {
            string config = Path.Combine(folder.FullName, "config");
            string knownHosts = Path.Combine(folder.FullName, "known_hosts");
            await File.WriteAllTextAsync(config, "IdentityFile none\nIdentityAgent none\n");

            LimitedProgramResult result = await RunAsync([
                "connect",
                "127.0.0.1",
                "--port",
                port,
                "--user",
                "u",
                "--config",
                config,
                "--known-hosts",
                knownHosts,
            ]);

            Assert.True(result.ExitCode == 255, result.Text);
            Assert.Empty(result.Output);
            Assert.StartsWith($"Could not connect to 127.0.0.1:{port}", result.Error, StringComparison.Ordinal);
            Assert.DoesNotContain("   at ", result.Text, StringComparison.Ordinal);
            Assert.False(File.Exists(knownHosts));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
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

    // Both samples are what an application copies, so they need nothing that switches a warning off.
    [Theory]
    [InlineData("samples/Darkraise.Remote.Sample")]
    [InlineData("samples/Darkraise.Remote.WindowsSample")]
    public void Project_SuppressesNothing(string folder)
    {
        string root = CallSiteCensus.RepositoryRoot();
        string[] files =
        [
            .. Directory
                .EnumerateFiles(Path.Combine(root, folder), "*.cs*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
                .Where(file => !file.Split('/').Any(part => part is "bin" or "obj")),
        ];

        Assert.Contains(files, file => file.EndsWith(".csproj", StringComparison.Ordinal));
        Assert.Contains(files, file => file.EndsWith("Program.cs", StringComparison.Ordinal));
        Assert.All(
            files,
            file =>
            {
                string text = File.ReadAllText(Path.Combine(root, file));
                foreach (string word in new[] { "NoWarn", "WarningsNotAsErrors", "#pragma warning", "SuppressMessage" })
                {
                    Assert.False(text.Contains(word, StringComparison.Ordinal), $"{file} has {word}");
                }
            }
        );
    }

    private static Task<LimitedProgramResult> RunAsync(string[] arguments, params (string Name, string? Value)[] environment) =>
        LimitedProgram.Require("dotnet", Limit).RunAsync([], [SampleAssembly, .. arguments], environment);
}
