using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// One login over the packet seam, with the test as the server. RunAsync has a function answer every message of the client. A
// test that cares for the moment starts the login instead, receives and sends by itself, and ends it with EndAsync.
internal sealed class ScriptedLogin : IAsyncDisposable
{
    public const string UserName = "user";

    // Ends a test whose login waits for what never comes.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _limit = CancellationTokenSource.CreateLinkedTokenSource(
        TestContext.Current.CancellationToken
    );
    private readonly List<LoginMessage> _messages = [];

    public ScriptedLogin(
        SshAlgorithms? algorithms = null,
        RemoteLimits? limits = null,
        TimeProvider? time = null,
        ISimpleLogger? logger = null
    )
    {
        _limit.CancelAfter(Limit);
        Link = new MemoryPacketLink(algorithms, limits, time, logger);
    }

    public MemoryPacketLink Link { get; }

    public NextLayer Next { get; } = new();

    public TimeSpan RoundTripTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public Action<string>? Banner { get; init; }

    // Whether the system of the client makes signatures with SHA-1. Null asks the one that the test runs on.
    public Func<bool>? SystemSignsSha1 { get; init; }

    // What runs the callbacks.
    public TaskScheduler Scheduler { get; init; } = TaskScheduler.Default;

    public CancellationToken Token => _limit.Token;

    // What the client has said and the test has received.
    public IReadOnlyList<LoginMessage> Messages => _messages;

    // The same in a few words each (LoginMessage), without the request for the service, which every login starts with.
    public IEnumerable<string> Heard => _messages.Skip(1).Select(message => message.ToString());

    // The attempts of a login that has succeeded. Those of one that failed are in its exception.
    public IReadOnlyList<SshAuthenticationAttempt>? Attempts => Result?.Attempts;

    // All that a login that has succeeded tells the connection.
    public SshAuthenticationResult? Result { get; private set; }

    // Completes with the method that let the user in.
    public async Task<string> Start(IReadOnlyList<SshAuthenticationMethod> methods, CancellationToken cancellationToken = default)
    {
        var options = new SshAuthenticationOptions
        {
            UserName = UserName,
            Methods = methods,
            RoundTripTimeout = RoundTripTimeout,
            Banner = Banner,
            SystemSignsSha1 = SystemSignsSha1,
            Scheduler = Scheduler,
        };
        Result = await SshAuthenticator.AuthenticateAsync(Link, options, Next, cancellationToken);
        return Result.Method;
    }

    // The client's next message.
    public async Task<LoginMessage> ReceiveAsync()
    {
        var message = new LoginMessage(await Link.ReceiveAsync(Token));
        _messages.Add(message);
        return message;
    }

    public void Send(params byte[][] payloads)
    {
        foreach (byte[] payload in payloads)
        {
            Link.Deliver(payload);
        }
    }

    // Accepts the service and refuses the first request, which tells the client these methods.
    public async Task GreetAsync(params string[] methods)
    {
        Assert.Equal("service ssh-userauth", (await ReceiveAsync()).ToString());
        Send(LoginWire.ServiceAccept);
        Assert.Equal("none", (await ReceiveAsync()).ToString());
        Send(LoginWire.Failure(methods));
    }

    // Returns the method that let the user in, or throws what the login ended with. The link is closed then, and all that the
    // client has said was received.
    public async Task<string> EndAsync(Task<string> login)
    {
        try
        {
            return await login.WaitAsync(Token);
        }
        finally
        {
            await Link.DisposeAsync();
            await ReceiveRestAsync(static _ => []);
        }
    }

    // Plays the whole login: accepts the service, and has the function answer everything behind it.
    public async Task<string> RunAsync(
        IReadOnlyList<SshAuthenticationMethod> methods,
        Func<LoginMessage, byte[][]> answer,
        CancellationToken cancellationToken = default
    )
    {
        Task<string> login = Start(methods, cancellationToken);
        Task serving = ServeAsync(answer);
        try
        {
            return await login.WaitAsync(Token);
        }
        finally
        {
            await Link.DisposeAsync();
            await serving;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Link.DisposeAsync();
        _limit.Dispose();
    }

    // Something wrong with a message of the client ends the login too, which would wait for its answer otherwise.
    private async Task ServeAsync(Func<LoginMessage, byte[][]> answer)
    {
        try
        {
            await ReceiveRestAsync(message => message.Number == 5 ? [LoginWire.ServiceAccept] : answer(message));
        }
        catch (Exception)
        {
            await Link.DisposeAsync();
            throw;
        }
    }

    private async Task ReceiveRestAsync(Func<LoginMessage, byte[][]> answer)
    {
        while (true)
        {
            LoginMessage message;
            try
            {
                message = await ReceiveAsync();
            }
            catch (EndOfStreamException)
            {
                return;
            }

            Send(answer(message));
        }
    }
}
