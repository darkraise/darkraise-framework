using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;

namespace Darkraise.Tests.Remote.Behaviour;

// The shell of an announced server, for a test that needs an answer of the host.
internal static class HostCommands
{
    // What a command prints that has to succeed.
    public static async Task<string> AskAsync(this SshConnection connection, string command, SshCommandOptions? options = null)
    {
        SshCommandResult result = await connection.RunCommandAsync(command, options, TestContext.Current.CancellationToken);
        string error = Encoding.UTF8.GetString(result.StandardError.Span);
        Assert.True(result.Exit == new TerminalExit(0), $"The host ended {command} with {result.Exit}: {error}");
        return Encoding.UTF8.GetString(result.StandardOutput.Span).TrimEnd('\n');
    }
}
