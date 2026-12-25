using System.Net;
using System.Net.Sockets;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What a forward leaves behind of its port. No other test runs meanwhile: the system could give one of them the port, and on
// Linux a program that one of them starts holds a copy of every open socket for a moment, which keeps the port taken although the
// forward has closed it.
[CollectionDefinition(nameof(ForwardPortTests), DisableParallelization = true)]
[Collection(nameof(ForwardPortTests))]
public sealed class ForwardPortTests
{
    // Whoever hears of the loss may listen there himself, and no program is left hanging.
    [Fact(Timeout = ForwardFace.Limit)]
    public async Task A_port_is_free_as_soon_as_the_connection_is_lost()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(
            SshForwardRequest.Local(SshForwardAddress.Loopback(0), SshForwardAddress.Loopback(9))
        );
        int port = forward.BoundTo!.Port;
        using Socket passedOn = await ForwardFace.DialAsync(forward);
        await face.ConfirmAsync(ForwardFace.OpenOf(passedOn, "localhost", 9));
        using Socket waiting = await ForwardFace.DialAsync(forward);
        await face.Server.ReceiveAsync();

        face.Lose();

        using (ForwardFace.Listen(new IPEndPoint(IPAddress.Loopback, port))) { }
        await ForwardFace.ExpectResetAsync(passedOn);
        await ForwardFace.ExpectResetAsync(waiting);
    }
}
