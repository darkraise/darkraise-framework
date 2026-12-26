using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Many commands on one connection.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshChannelTests(ITestOutputHelper output)
{
    // sshd's MaxSessions, unless its configuration says otherwise. Dropbear has no such limit.
    private const int OpenSshSessions = 10;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // All are open before the first byte is sent, and each gets its own bytes back. The sessions that OpenSSH has no room for are
    // refused in a way that says that a later try may do, and the others go on.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Many_commands_run_at_once(string server)
    {
        const int Count = 20;
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);

        Task<SshCommand>[] opening =
        [
            .. Enumerable.Range(0, Count).Select(_ => connection.StartCommandAsync("cat", cancellationToken: Token)),
        ];
        var commands = new List<SshCommand>();
        var refusals = new List<SshChannelException>();
        foreach (Task<SshCommand> command in opening)
        {
            try
            {
                commands.Add(await command);
            }
            catch (SshChannelException e)
            {
                refusals.Add(e);
            }
        }

        await Task.WhenAll(commands.Select((command, number) => EchoAsync(command, number)));

        Assert.Equal(announced.Software == "openssh" ? OpenSshSessions : Count, commands.Count);
        foreach (SshChannelException refusal in refusals)
        {
            output.WriteLine($"{refusal.Reason}: {refusal.Message}");
            Assert.Equal(SshChannelOpenFailure.ConnectFailed, refusal.Reason);
            Assert.True(refusal.IsTransient);
        }
    }

    // OpenSSH has the place of a session free again only some time after both sides have closed it, so the next one may come too
    // early. Whoever tries again what is transient gets through.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task Commands_follow_each_other_without_a_gap(string server)
    {
        const int Count = 40;
        const int MostTries = 200;
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        int started = 0;
        int refused = 0;

        await Task.WhenAll(Enumerable.Range(0, OpenSshSessions).Select(_ => RunOneAfterTheOtherAsync()));

        output.WriteLine($"{server} refused {refused} sessions in {Count} commands.");

        async Task RunOneAfterTheOtherAsync()
        {
            for (int number = Interlocked.Increment(ref started); number <= Count; number = Interlocked.Increment(ref started))
            {
                Assert.Equal($"{number}", await AskPatientlyAsync($"echo {number}"));
            }
        }

        async Task<string> AskPatientlyAsync(string command)
        {
            for (int tries = 1; ; tries++)
            {
                try
                {
                    return await connection.AskAsync(command);
                }
                catch (SshChannelException e) when (e.IsTransient && tries < MostTries)
                {
                    Interlocked.Increment(ref refused);
                    await Task.Delay(10, Token);
                }
            }
        }
    }

    private static async Task EchoAsync(SshCommand command, int number)
    {
        byte[] sent = new byte[100_000];
        new Random(number).NextBytes(sent);
        await using (command)
        {
            await command.StandardInput.WriteAsync(sent, Token);
            await command.StandardInput.DisposeAsync();
            using var received = new MemoryStream();
            await command.StandardOutput.CopyToAsync(received, Token);

            Assert.True(sent.AsSpan().SequenceEqual(received.ToArray()), $"The command {number} gave other bytes back.");
            Assert.Equal(new TerminalExit(0), await command.Completion.WaitAsync(Token));
        }
    }
}
