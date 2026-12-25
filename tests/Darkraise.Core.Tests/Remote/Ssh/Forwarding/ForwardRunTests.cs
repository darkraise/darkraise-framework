using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// How a run of a forward ends, whichever side it listens on. The tests of the forwards show the rest.
public sealed class ForwardRunTests
{
    private const int Limit = ForwardFace.Limit;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A connection may be lost while the forward is being stopped. Whoever has lost it goes on to say that everything has ended,
    // which it has when the sockets are closed and not when somebody has begun to close them.
    [Fact(Timeout = Limit)]
    public async Task Whoever_cuts_the_connections_second_waits_for_the_first()
    {
        await using var face = new ForwardFace();
        SshForward forward = face.Forwards.Add(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
        await using var run = new IdleRun(forward, face.Server.Client);
        using var isCutting = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        using CancellationTokenRegistration slow = run.Cut.Register(() =>
        {
            isCutting.Set();
            goOn.Wait(Token);
        });

        Task first = Task.Run(run.Abort, Token);
        isCutting.Wait(Token);
        Task second = Task.Run(run.Abort, Token);
        try
        {
            await Assert.ThrowsAsync<TimeoutException>(() => second.WaitAsync(TimeSpan.FromMilliseconds(100), Token));
        }
        finally
        {
            goOn.Set();
        }

        await first;
        await second;
    }

    // A program may be taken in the moment in which the forward stops. Were its place lost, a forward that is started and stopped
    // often would take nobody any more in the end.
    [Fact(Timeout = Limit)]
    public async Task A_connection_that_comes_to_a_closed_run_gives_its_place_back()
    {
        await using var face = new ForwardFace();
        SshForward forward = await face.StartAsync(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)));
        await using var run = new IdleRun(forward, face.Server.Client);
        int places = forward.Places.CurrentCount;
        await forward.Places.WaitAsync(Token);
        run.Close();

        Assert.False(run.Serve(new SshForwardConnection(forward, "", target: null)));

        Assert.Equal(places, forward.Places.CurrentCount);
        Assert.Empty(forward.Connections);
    }

    // It listens nowhere, and shows when its connections are cut.
    private sealed class IdleRun(SshForward forward, SshChannelMultiplexer channels) : ForwardRun(forward, channels, lastPort: 0)
    {
        public CancellationToken Cut => Aborted;

        public bool Serve(SshForwardConnection connection) =>
            TryServe(connection, static () => Task.FromResult<Exception?>(null));

        protected override Task<SshForwardAddress> ListenAsync(SshForwardAddress address) => Task.FromResult(address);

        protected override void StopListening() { }
    }
}
