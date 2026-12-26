using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.WindowsSample;
using Darkraise.Tests.Remote.Sample;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote.Sample;

// Starts darkraise-remote-windows-sample in the process, with a terminal in memory. What would look into the ~/.ssh of this machine
// throws, and so does what would reach its Credential Manager, unless a test gives a store.
internal static class WindowsSample
{
    private static readonly UserFiles NoFiles = new(
        static () => throw new InvalidOperationException("the known_hosts file of the user"),
        static () => throw new InvalidOperationException("the ssh_config files of the user")
    );

    public static async Task<int> RunAsync(
        ScriptedTerminal terminal,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken,
        ICredentialVault? vault = null,
        SshAgentConnector? pageant = null
    )
    {
        SshAgentConnector agent =
            pageant
            ?? new PageantConnector(
                static () => throw new InvalidOperationException("the pipes of Pageant"),
                static () => throw new InvalidOperationException("the window of Pageant"),
                static (_, _) => throw new InvalidOperationException("a message to Pageant")
            );
        Command? command = Command.Parse(args, agent, out string reason);
        Assert.True(command is not null, reason);
        IRemoteSecretStore store = new WindowsSecretStore("Darkraise.Tests", vault ?? new FakeCredentialVault { Error = 5 });
        return await command!.RunAsync(terminal, NoFiles, store, cancellationToken);
    }
}
