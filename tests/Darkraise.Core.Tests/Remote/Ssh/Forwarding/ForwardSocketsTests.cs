using System.Net.Sockets;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What a forward does to the sockets that it has taken, as far as the programs at the other end do not see it. What they see is in
// the tests of the forwards.
public sealed class ForwardSocketsTests : IDisposable
{
    private const int Limit = ForwardFace.Limit;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("drf-");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    // Otherwise the echo of a key would wait until the program has confirmed the one before it.
    [Fact(Timeout = Limit)]
    public async Task What_is_written_to_a_program_leaves_at_once()
    {
        using Socket listener = ForwardFace.Listen();
        using Socket client = await ForwardFace.DialAsync(listener.LocalEndPoint!);
        using Socket program = await listener.AcceptAsync(Token);
        Assert.False(program.NoDelay);

        ForwardSockets.SendAtOnce(program);

        Assert.True(program.NoDelay);

        // The forward may have closed it by then.
        program.Dispose();
        ForwardSockets.SendAtOnce(program);
    }

    // It has no such option, and answers with an error to whoever sets it.
    [Fact(Timeout = Limit)]
    public async Task A_socket_of_this_machine_is_left_as_it_is()
    {
        Assert.SkipUnless(Socket.OSSupportsUnixDomainSockets, "This system has no Unix sockets.");
        var address = new UnixDomainSocketEndPoint(Path.Combine(_folder.FullName, "s"));
        using Socket listener = ForwardFace.Listen(address);
        using Socket client = await ForwardFace.DialAsync(address);
        using Socket program = await listener.AcceptAsync(Token);

        ForwardSockets.SendAtOnce(program);

        await ForwardFace.SayAsync(program, "a"u8.ToArray());
        Assert.Equal("a"u8.ToArray(), await ForwardFace.ReadAsync(client, 1));
    }
}
