using System.Net.Sockets;
using System.Threading.Channels;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Ssh.Forwarding;

// What a listener reports beside the programs that it has taken. No real one can be made to run out of descriptors, so the test
// says what each accept does.
public sealed class ForwardAcceptLoopTests : IDisposable
{
    private const int Limit = ForwardFace.Limit;

    private readonly ManualClock _clock = new();
    private readonly SemaphoreSlim _places = new(2);
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(
        TestContext.Current.CancellationToken
    );
    private readonly Channel<Func<Socket>> _script = Channel.CreateUnbounded<Func<Socket>>();
    private readonly Channel<Socket> _served = Channel.CreateUnbounded<Socket>();
    private readonly List<Socket> _programs = [];
    private int _accepts;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _stop.Dispose();
        _places.Dispose();
        _programs.ForEach(static program => program.Dispose());
    }

    // It had connected and has gone before anybody took it.
    [Theory(Timeout = Limit)]
    [InlineData(SocketError.ConnectionAborted)]
    [InlineData(SocketError.ConnectionReset)]
    public async Task A_program_that_has_gone_already_is_passed_over(SocketError error)
    {
        Task<SocketException?> loop = StartLoop();
        Fail(error);
        Socket program = Connect();

        Assert.Same(program, await _served.Reader.ReadAsync(Token));

        await _stop.CancelAsync();
        Assert.Null(await loop);
        Assert.Equal(1, _places.CurrentCount);
    }

    // Trying again at once would find the same and keep a processor busy with it.
    [Theory(Timeout = Limit)]
    [InlineData(SocketError.TooManyOpenSockets)]
    [InlineData(SocketError.NoBufferSpaceAvailable)]
    [InlineData(SocketError.NetworkDown)]
    [InlineData(SocketError.HostUnreachable)]
    public async Task A_system_that_has_no_socket_to_give_is_asked_again_a_second_later(SocketError error)
    {
        Task<SocketException?> loop = StartLoop();
        Fail(error);
        Socket program = Connect();

        await _clock.AdvanceWhenArmedAsync(TimeSpan.FromMilliseconds(999));
        Assert.Equal(1, Volatile.Read(ref _accepts));
        Assert.Equal(1, _clock.Armed);
        _clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Same(program, await _served.Reader.ReadAsync(Token));

        // Whoever stops the forward does not wait for the pause either.
        Fail(error);
        while (_clock.Armed == 0)
        {
            await Task.Delay(1, Token);
        }

        await _stop.CancelAsync();
        Assert.Null(await loop);
    }

    [Fact(Timeout = Limit)]
    public async Task Any_other_error_is_the_end_of_the_listener()
    {
        Task<SocketException?> loop = StartLoop();
        SocketException error = Fail(SocketError.InvalidArgument);

        Assert.Same(error, await loop);
        Assert.Equal(2, _places.CurrentCount);
    }

    // Those that nobody has a place for wait in the system's queue, where they cost nothing here.
    [Fact(Timeout = Limit)]
    public async Task Nobody_is_taken_while_there_is_no_place()
    {
        Task<SocketException?> loop = StartLoop();
        Connect();
        Connect();
        Socket third = Connect();
        await _served.Reader.ReadAsync(Token);
        await _served.Reader.ReadAsync(Token);
        Assert.Equal(0, _places.CurrentCount);
        Assert.Equal(2, Volatile.Read(ref _accepts));

        _places.Release();

        Assert.Same(third, await _served.Reader.ReadAsync(Token));
        Assert.Equal(0, _places.CurrentCount);
        await _stop.CancelAsync();
        Assert.Null(await loop);
    }

    // It is connected already, and an end in order would be an empty answer of the target that it wants to reach.
    [Fact(Timeout = Limit)]
    public async Task A_program_that_still_waits_for_a_place_at_the_end_is_reset()
    {
        using Socket listener = ForwardFace.Listen();
        using Socket client = await ForwardFace.DialAsync(listener.LocalEndPoint!);
        Socket program = await listener.AcceptAsync(Token);
        _programs.Add(program);
        _script.Writer.TryWrite(() =>
        {
            // The loop of another address has taken the last places meanwhile.
            _places.Wait(Token);
            _places.Wait(Token);
            return program;
        });
        Task<SocketException?> loop = StartLoop();
        await ForwardFace.UntilAsync(() => _places.CurrentCount == 0);

        await _stop.CancelAsync();

        Assert.Null(await loop);
        Assert.False(_served.Reader.TryRead(out _));
        await ForwardFace.ExpectResetAsync(client);
    }

    // A forward on two addresses has two loops, and all programs may come to the one of them.
    [Fact(Timeout = Limit)]
    public async Task A_loop_that_nobody_connects_to_keeps_no_place()
    {
        Task<SocketException?> idle = ForwardAcceptLoop.RunAsync(
            static async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("Nobody connects here.");
            },
            _places,
            static _ => { },
            _clock,
            _stop.Token
        );
        Task<SocketException?> busy = StartLoop();
        Connect();
        Connect();

        await _served.Reader.ReadAsync(Token);
        await _served.Reader.ReadAsync(Token);

        await _stop.CancelAsync();
        Assert.Null(await idle);
        Assert.Null(await busy);
    }

    private Task<SocketException?> StartLoop() =>
        ForwardAcceptLoop.RunAsync(
            async token =>
            {
                Interlocked.Increment(ref _accepts);
                Func<Socket> next = await _script.Reader.ReadAsync(token);
                return next();
            },
            _places,
            program => _served.Writer.TryWrite(program),
            _clock,
            _stop.Token
        );

    private Socket Connect()
    {
        var program = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _programs.Add(program);
        _script.Writer.TryWrite(() => program);
        return program;
    }

    private SocketException Fail(SocketError error)
    {
        var failure = new SocketException((int)error);
        _script.Writer.TryWrite(() => throw failure);
        return failure;
    }
}
