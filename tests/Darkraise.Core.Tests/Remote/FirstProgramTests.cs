// README:first-program
using System.Globalization;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.KnownHosts;
// README:end
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Sample;

namespace Darkraise.Tests.Remote;

// The whole program of the README's section "A first program": its usings are the ones above and its statements the body of
// RunAsync, in which `args` is the command line and `Console` a console of the test's own.
public sealed class FirstProgramTests
{
    private const int Limit = 60_000;

    [Theory(Timeout = Limit)]
    [InlineData("yes", 0, "Linux web 6.12.0\n")]
    [InlineData("no", 255, "")]
    public async Task A_first_program_that_stands_alone(string answer, int status, string output)
    {
        await using var server = new SampleServer
        {
            Program = static async session =>
            {
                await session.Output.WriteAsync("Linux web 6.12.0\n"u8.ToArray());
                await session.ExitAsync(0);
                return true;
            },
        };
        string knownHosts = server.PathOf("known_hosts");
        string port = server.Endpoint.Port.ToString(CultureInfo.InvariantCulture);
        string[] args = ["127.0.0.1", port, "user", SampleServer.KeyFileOf(PeerKeys.Ed25519UserFile), knownHosts];
        var console = new ScriptedConsole(answer);

        Assert.Equal(status, await RunAsync(args, console));
        Assert.StartsWith($"127.0.0.1:{port} is new. Is SHA256:", console.Written);
        if (status == 0)
        {
            Assert.EndsWith("its key? (yes/no) " + output, console.Written);
            Assert.StartsWith($"[127.0.0.1]:{port} ssh-ed25519 ", await File.ReadAllTextAsync(knownHosts, Token));

            // The key is known now, so nobody is asked.
            var second = new ScriptedConsole("no");
            Assert.Equal(0, await RunAsync(args, second));
            Assert.Equal(output, second.Written);
        }
        else
        {
            Assert.False(File.Exists(knownHosts));
        }
    }

    [Fact]
    public async Task A_first_program_without_its_arguments_says_which_it_takes()
    {
        var console = new ScriptedConsole("");

        Assert.Equal(2, await RunAsync(["web"], console));
        Assert.Equal("Arguments: host port user key-file known-hosts-file\n", console.Written);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

#pragma warning disable IDE1006, CA1707 // `Console` is a parameter here and a type in the README.
    private static async Task<int> RunAsync(string[] args, ScriptedConsole Console)
#pragma warning restore IDE1006, CA1707
    {
        // README:first-program
        if (args is not [string host, string port, string user, string keyFile, string knownHosts])
        {
            Console.WriteLine("Arguments: host port user key-file known-hosts-file");
            return 2;
        }

        var verifier = new KnownHostsVerifier(new KnownHostsFile(knownHosts), AskAboutKeyAsync) { ReadOnlyFiles = [] };
        var options = new SshConnectionOptions(host, user, verifier)
        {
            Port = int.Parse(port, CultureInfo.InvariantCulture),
            Authentication = [new SshPublicKeyAuthentication([keyFile])],
        };
        try
        {
            await using SshConnection connection = await SshConnection.ConnectAsync(options);
            SshCommandResult result = await connection.RunCommandAsync("uname -a");
            Console.Write(Encoding.UTF8.GetString(result.StandardOutput.Span));
            return result.Exit.ExitCode ?? 1;
        }
        catch (RemoteException failure)
        {
            // Whatever the host, the way to it, the key or the login did wrong. The message can be shown as it is.
            Console.WriteLine(failure.Message);
            return 255;
        }

        ValueTask<HostKeyAnswer> AskAboutKeyAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
        {
            Console.Write($"{prompt.Context.Endpoint} is new. Is {prompt.Context.Fingerprint} its key? (yes/no) ");
            bool isRight = Console.ReadLine() == "yes";
            return ValueTask.FromResult(isRight ? HostKeyAnswer.AcceptAndRemember : HostKeyAnswer.Reject);
        }
        // README:end
    }

    private sealed class ScriptedConsole(string answer)
    {
        private readonly StringBuilder _written = new();

        public string Written => _written.ToString();

        public void Write(string text) => _written.Append(text);

        public void WriteLine(string text) => _written.Append(text).Append('\n');

        public string? ReadLine() => answer;
    }
}
