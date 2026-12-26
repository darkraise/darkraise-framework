using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh.Configuration;
using Darkraise.Tests.Remote.Ssh.Forwarding;
using Darkraise.Tests.Remote.Ssh.Keys;

namespace Darkraise.Tests.Remote.Ssh;

// The sample of the README's section "Reading ssh_config". It is the body between its two markers, line for line, run here
// against two scripted servers of which the first is the jump host.
public sealed class SshHostResolverSampleTests : IDisposable
{
    private const string Password = "the bastion's";

    private readonly ConfigurationFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = 60_000)]
    public async Task A_host_of_the_file_is_reached_by_its_name()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using var web = new SshServerPeer(
            new SshServerPeerOptions
            {
                UserName = "deploy",
                UserKeys = [SshPublicKey.Parse(OpenSshKeyFileTests.Ed25519Public)],
                Methods = ["publickey"],
                Program = static async session =>
                {
                    await session.Output.WriteAsync(Encoding.ASCII.GetBytes($"welcome to a {session.TerminalType}"));
                    await session.ExitAsync(0);
                },
            }
        );
        await using var bastion = new SshServerPeer(
            new SshServerPeerOptions
            {
                HostKeys = [PeerKeys.OtherEd25519Host],
                UserName = "alice",
                Password = Password,
                Methods = ["password"],
                Program = session => SshJumpRouteTests.LeadAsync(session, web),
            }
        );
        _folder.Write(OpenSshKeyFileTests.Aes256Ctr, ".ssh", "deploy");

        // Another window that is connected to the host has the port of its first forward.
        using Socket holder = ForwardFace.Listen();
        int taken = ForwardFace.PortOf(holder);
        string file = _folder.Write(
            $"""
            IdentityAgent none
            Host web
              Hostname web.internal
              User deploy
              IdentityFile ~/.ssh/deploy
              ProxyJump alice@bastion
              LocalForward {taken} localhost:5432
              RemoteForward 9000 localhost:80
              SetEnv TERM=vt220
              Compression yes
            """,
            ".ssh",
            "config"
        );
        var configuration = new SshConfiguration { Machine = _folder.Machine with { Variable = static _ => null } };
        ConnectionRoute proxy = bastion.Route;
        var window = new TerminalWindow();

        // README:ssh-config
        // One resolver serves the whole application. Without a configuration it reads the files that OpenSSH reads.
        var resolver = new SshHostResolver(configuration)
        {
            ConfirmHostKey = window.ConfirmAsync,
            AskPassphrase = window.AskPassphraseAsync,
            AskPassword = window.AskPasswordAsync,
        };

        // Throws an SshConfigurationException at a line that must not be passed over, such as a ProxyCommand.
        SshResolvedHost host = await resolver.ResolveAsync("web", cancellationToken);
        foreach (SshUnappliedDirective line in host.NotApplied)
        {
            // The texts are those of the file, control characters included.
            string place = $"{RemoteText.Escape(line.Directive.File)}, line {line.Directive.Line}";
            window.Show($"{place}: {RemoteText.Escape(line.Directive.Keyword)} is not applied.");
        }

        // The files know nothing of a proxy of the application's. It stands in front of the host that is dialled first.
        (host.JumpHosts.Count > 0 ? host.JumpHosts[0] : host.Options).Route = proxy;
        await using SshConnection connection = await SshConnection.ConnectAsync(host.Options, cancellationToken);
        foreach (SshForwardRequest request in host.Forwards)
        {
            try
            {
                await connection.AddForward(request).StartAsync(cancellationToken);
            }
            catch (SshForwardException e)
            {
                // ssh goes on without a forward too.
                window.Show(e.Message);
            }
        }

        await using SshShell shell = await connection.OpenShellAsync(host.ShellOptions, cancellationToken);
        await window.RunAsync(shell, cancellationToken);
        // README:end

        Assert.Equal(
            [
                $"{RemoteText.Escape(file)}, line 10: Compression is not applied.",
                "Is this the key of bastion?",
                "The password of alice?",
                "Is this the key of web.internal?",
                "The passphrase of deploy?",
                $"This machine cannot listen on localhost:{taken}: the port is in use.",
            ],
            window.Shown.ToArray()
        );
        Assert.Equal("welcome to a vt220", window.Text);
        Assert.Equal(["Failed ", "Listening localhost:9000"], connection.Forwards.Select(one => $"{one.State} {one.BoundTo}"));
    }

    // Stands for the window of an application that shows a terminal and asks its user.
    private sealed class TerminalWindow
    {
        // One question comes after the other.
        public List<string> Shown { get; } = [];

        public string Text { get; private set; } = "";

        public void Show(string text) => Shown.Add(text);

        public ValueTask<HostKeyAnswer> ConfirmAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
        {
            Show($"Is this the key of {prompt.Context.Endpoint.Host}?");
            return ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember);
        }

        public ValueTask<RemoteSecret?> AskPassphraseAsync(SshPassphraseRequest request, CancellationToken cancellationToken)
        {
            Show($"The passphrase of {Path.GetFileName(request.Path)}?");
            return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(OpenSshKeyFileTests.Passphrase));
        }

        public ValueTask<RemoteSecret?> AskPasswordAsync(SshPasswordRequest request, CancellationToken cancellationToken)
        {
            Show($"The password of {request.UserName}?");
            return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText(Password));
        }

        // Shows what the terminal prints until its program ends.
        public async Task RunAsync(SshShell terminal, CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[256];
            int read;
            while ((read = await terminal.ReadAsync(buffer, cancellationToken)) > 0)
            {
                Text += Encoding.ASCII.GetString(buffer, 0, read);
            }
        }
    }
}
