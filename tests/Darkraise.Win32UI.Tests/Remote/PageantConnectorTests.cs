using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Win32UI.Remote;
using Microsoft.Extensions.Time.Testing;

namespace Darkraise.Win32UI.Tests.Remote;

// Every connector here gets its pipes and its window from the test, so none meets the Pageant of the user. Where there is a pipe,
// the clock of the 2 seconds is the test's and stands still: a slow machine changes nothing.
public sealed class PageantConnectorTests
{
    // Milliseconds; far more than a test here takes, so that a connect that hangs fails its test.
    private const int Limit = 30_000;

    // No handle of a real window: only the test's own delegates get it.
    private const nint Window = 42;

    [Fact(Timeout = Limit)]
    public async Task A_pipe_is_taken_and_the_window_is_not_looked_for()
    {
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(name);
        bool isWindowWanted = false;
        var connector = new PageantConnector(
            () => [name],
            () =>
            {
                isWindowWanted = true;
                return Window;
            },
            NoSend
        )
        {
            Time = new FakeTimeProvider(),
        };

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);

        await AssertAreJoinedAsync(stream, server);
        Assert.False(isWindowWanted);
    }

    // Windows does not tell the case of a user's name apart, and the pipe has it as Pageant found it.
    [Fact(Timeout = Limit)]
    public async Task The_pipe_with_the_name_of_the_user_is_taken_before_others()
    {
        string other = FakePageant.NewPipeName();
        string own = $"pageant.{Environment.UserName.ToUpperInvariant()}.{FakePageant.NewSuffix()}";
        await using NamedPipeServerStream otherServer = FakePageant.Serve(other);
        await using NamedPipeServerStream ownServer = FakePageant.Serve(own);
        var connector = new PageantConnector(() => [other, own], NoWindow, NoSend) { Time = new FakeTimeProvider() };

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);

        await AssertAreJoinedAsync(stream, ownServer);
    }

    // Any user of the computer can make pipes with Pageant's name, and none of them may use the time up that is there for all.
    [Fact(Timeout = Limit)]
    public async Task Pipes_that_are_taken_do_not_hide_the_one_that_answers()
    {
        List<TakenPipe> taken = [];
        try
        {
            for (int i = 0; i < 5; i++)
            {
                taken.Add(new TakenPipe());
            }

            string name = FakePageant.NewPipeName();
            await using NamedPipeServerStream server = FakePageant.Serve(name);
            var connector = new PageantConnector(() => [.. taken.Select(pipe => pipe.Name), name], NoWindow, NoSend)
            {
                Time = new FakeTimeProvider(),
            };

            // A connector that waited 2 seconds for each would come 5 seconds too late.
            await using Stream stream = await connector
                .ConnectAsync(TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            await AssertAreJoinedAsync(stream, server);
        }
        finally
        {
            taken.ForEach(pipe => pipe.Dispose());
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_pipe_that_is_taken_is_tried_again_until_it_is_free()
    {
        using var taken = new TakenPipe();
        var connector = new PageantConnector(() => [taken.Name], NoWindow, NoSend) { Time = new FakeTimeProvider() };
        Task<Stream> connecting = connector.ConnectAsync(TestContext.Current.CancellationToken);

        // Time to meet the pipe while it is taken. Where that is too short, the test sees less and still passes.
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(connecting.IsCompleted);
        Task accepting = taken.SetFreeAsync(TestContext.Current.CancellationToken);

        await using Stream stream = await connecting;
        await accepting;
        await AssertAreJoinedAsync(stream, taken.Server);
    }

    [Fact(Timeout = Limit)]
    public async Task Two_seconds_for_all_pipes_and_the_window_is_next()
    {
        using var taken = new TakenPipe();
        var time = new FakeTimeProvider();
        var searching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool isWindowWanted = false;
        var connector = new PageantConnector(
            () =>
            {
                searching.SetResult();
                return [taken.Name];
            },
            () =>
            {
                Volatile.Write(ref isWindowWanted, true);
                return Window;
            },
            NoSend
        )
        {
            Time = time,
        };
        Task<Stream> connecting = connector.ConnectAsync(TestContext.Current.CancellationToken);
        await searching.Task;

        time.Advance(TimeSpan.FromMilliseconds(1999));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(Volatile.Read(ref isWindowWanted));
        time.Advance(TimeSpan.FromMilliseconds(1));

        await using Stream stream = await connecting;
        Assert.True(Volatile.Read(ref isWindowWanted));
        Assert.True(stream.CanWrite);
    }

    // The clock stands still, so a connector that tried it again would never come to the window.
    [Fact(Timeout = Limit)]
    public async Task A_pipe_that_does_not_open_is_passed_over()
    {
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(
            name,
            client: new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)
        );
        var connector = new PageantConnector(() => [name], () => Window, NoSend) { Time = new FakeTimeProvider() };

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.IsNotType<NamedPipeClientStream>(stream);
    }

    [Fact(Timeout = Limit)]
    public async Task A_pipe_of_another_owner_is_passed_over()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        Assert.SkipUnless(
            identity.Owner is not null && identity.Owner != identity.User,
            "Only an elevated program can make a pipe that does not belong to its user."
        );
        string stranger = FakePageant.NewPipeName();
        string own = FakePageant.NewPipeName();
        await using NamedPipeServerStream strangerServer = FakePageant.Serve(stranger, owner: identity.Owner);
        await using NamedPipeServerStream ownServer = FakePageant.Serve(own);
        var connector = new PageantConnector(() => [stranger, own], NoWindow, NoSend) { Time = new FakeTimeProvider() };

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);

        await AssertAreJoinedAsync(stream, ownServer);
    }

    // Whoever made the pipe may be anybody until its owner is known, and a server can act as its client while that lets it.
    [Fact(Timeout = Limit)]
    public async Task The_server_of_a_pipe_does_not_learn_who_asks()
    {
        const int cantOpenAnonymous = 1347;
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(name);
        var connector = new PageantConnector(() => [name], NoWindow, NoSend) { Time = new FakeTimeProvider() };

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);
        await AssertAreJoinedAsync(stream, server);

        IOException refusal = Assert.Throws<IOException>(() => server.GetImpersonationUserName());
        Assert.Equal(cantOpenAnonymous, refusal.HResult & 0xFFFF);
    }

    [Fact(Timeout = Limit)]
    public async Task What_fails_on_the_way_to_a_pipe_leads_to_the_window()
    {
        var connector = new PageantConnector(
            static () => throw new UnauthorizedAccessException("No pipes for you."),
            static () => Window,
            static (_, mapping) =>
            {
                FakePageant.Answer(mapping, FakePageant.WithLength([12, 7]));
                return true;
            }
        );

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);
        await stream.WriteAsync(FakePageant.ListRequest, TestContext.Current.CancellationToken);
        byte[] answer = new byte[6];
        await stream.ReadExactlyAsync(answer, TestContext.Current.CancellationToken);

        Assert.Equal(FakePageant.WithLength([12, 7]), answer);
    }

    [Fact(Timeout = Limit)]
    public async Task Without_a_pipe_and_a_window_no_Pageant_answers()
    {
        var connector = new PageantConnector(static () => [], NoWindow, NoSend);

        RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connector.ConnectAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("No Pageant answers for this user.", error.Message);
        Assert.Equal(RemotePhase.Connecting, error.Phase);
        Assert.True(error.IsTransient);
        Assert.Null(error.InnerException);
    }

    [Fact(Timeout = Limit)]
    public async Task A_search_that_fails_is_no_Pageant_either_and_says_why()
    {
        var cause = new UnauthorizedAccessException("No windows for you.");
        var connector = new PageantConnector(static () => [], () => throw cause, NoSend);

        RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connector.ConnectAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("No Pageant answers for this user.", error.Message);
        Assert.True(error.IsTransient);
        Assert.Same(cause, error.InnerException);
    }

    [Fact(Timeout = Limit)]
    public async Task The_search_does_not_hold_up_the_calling_thread()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var returned = new ManualResetEventSlim();
        List<bool> isReturned = [];
        var connector = new PageantConnector(
            () =>
            {
                isReturned.Add(returned.Wait(Limit / 3, token));
                return [];
            },
            () =>
            {
                isReturned.Add(returned.Wait(Limit / 3, token));
                return 0;
            },
            NoSend
        );

        Task<Stream> connecting = connector.ConnectAsync(token);
        returned.Set();

        await Assert.ThrowsAsync<RemoteConnectionException>(() => connecting);
        Assert.Equal([true, true], isReturned);
    }

    [Fact(Timeout = Limit)]
    public async Task A_connect_that_was_cancelled_before_it_began_looks_for_nothing()
    {
        int searches = 0;
        var connector = new PageantConnector(
            () =>
            {
                searches++;
                return [];
            },
            () =>
            {
                searches++;
                return Window;
            },
            NoSend
        );

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connector.ConnectAsync(cancel.Token));

        Assert.Equal(0, searches);
    }

    [Fact(Timeout = Limit)]
    public async Task A_connect_that_is_cancelled_at_a_pipe_does_not_go_on_to_the_window()
    {
        using var taken = new TakenPipe();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var searching = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool isWindowWanted = false;
        var connector = new PageantConnector(
            () =>
            {
                searching.SetResult();
                return [taken.Name];
            },
            () =>
            {
                isWindowWanted = true;
                return Window;
            },
            NoSend
        )
        {
            Time = new FakeTimeProvider(),
        };
        Task<Stream> connecting = connector.ConnectAsync(cancel.Token);
        await searching.Task;

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting);
        Assert.False(isWindowWanted);
    }

    // Agent forwarding opens a connection for each channel.
    [Fact(Timeout = Limit)]
    public async Task One_connector_serves_two_connects_at_once()
    {
        string first = FakePageant.NewPipeName();
        string second = FakePageant.NewPipeName();
        await using NamedPipeServerStream firstServer = FakePageant.Serve(first);
        await using NamedPipeServerStream secondServer = FakePageant.Serve(second);
        var connector = new PageantConnector(() => [first, second], NoWindow, NoSend) { Time = new FakeTimeProvider() };

        Task<Stream> one = connector.ConnectAsync(TestContext.Current.CancellationToken);
        Task<Stream> other = connector.ConnectAsync(TestContext.Current.CancellationToken);

        await using Stream oneStream = await one;
        await using Stream otherStream = await other;
        await firstServer.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        await secondServer.WaitForConnectionAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = Limit)]
    public async Task The_keys_are_listed_through_the_pipe()
    {
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(name);
        Task serving = AnswerAsync(server, FakePageant.ListAnswer("behind the pipe"));
        var connector = new PageantConnector(() => [name], NoWindow, NoSend) { Time = new FakeTimeProvider() };

        await AssertListsAsync(connector, "behind the pipe").WaitAsync(TestContext.Current.CancellationToken);

        await serving;
    }

    [Fact(Timeout = Limit)]
    public async Task The_keys_are_listed_through_the_window()
    {
        List<nint> windows = [];
        List<byte[]> requests = [];
        var connector = new PageantConnector(
            static () => [],
            static () => Window,
            (window, mapping) =>
            {
                windows.Add(window);
                requests.Add(FakePageant.Answer(mapping, FakePageant.ListAnswer("behind the window")));
                return true;
            }
        );

        await AssertListsAsync(connector, "behind the window").WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Window, Assert.Single(windows));
        Assert.Equal(FakePageant.ListRequest, Assert.Single(requests));
    }

    // The client shows the text of the module's own exceptions, and of any other only the type.
    [Fact(Timeout = Limit)]
    public async Task A_window_that_does_not_answer_is_named_by_the_client()
    {
        var connector = new PageantConnector(static () => [], static () => Window, static (_, _) => false);
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(
            connector,
            cancellationToken: TestContext.Current.CancellationToken
        );

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.GetIdentitiesAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Contains("Pageant did not answer the request.", error.Message, StringComparison.Ordinal);
    }

    // Pageant's user may take minutes to type a passphrase, and nothing can call the message back meanwhile. Pageant may still
    // read the request then and write its answer, so the memory stays until it lets go.
    [Fact(Timeout = Limit)]
    public async Task A_client_that_is_disposed_does_not_wait_for_the_window()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var release = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connector = new PageantConnector(
            static () => [],
            static () => Window,
            (_, mapping) =>
            {
                asked.SetResult();
                try
                {
                    release.Wait(Limit, token);
                    left.SetResult(FakePageant.Answer(mapping, FakePageant.WithLength([12])));
                }
                catch (Exception error)
                {
                    left.SetException(error);
                }

                return true;
            }
        );
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(connector, cancellationToken: token);
        Task listing = client.GetIdentitiesAsync(token);
        await asked.Task;
        try
        {
            await client.DisposeAsync();

            await Assert.ThrowsAsync<ObjectDisposedException>(() => listing);
            Assert.False(left.Task.IsCompleted);
        }
        finally
        {
            release.Set();
            await left.Task;
        }

        Assert.Equal(FakePageant.ListRequest, await left.Task);
    }

    private static nint NoWindow() => 0;

    private static bool NoSend(nint window, string mapping) =>
        throw new InvalidOperationException("Nothing was to be sent to a window.");

    // What goes in at one end comes out at the other.
    private static async Task AssertAreJoinedAsync(Stream client, NamedPipeServerStream server)
    {
        if (!server.IsConnected)
        {
            await server.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        }

        byte[] received = new byte[3];
        await client.WriteAsync("ask"u8.ToArray(), TestContext.Current.CancellationToken);
        await server.ReadExactlyAsync(received, TestContext.Current.CancellationToken);
        Assert.Equal("ask", Encoding.ASCII.GetString(received));
        await server.WriteAsync("say"u8.ToArray(), TestContext.Current.CancellationToken);
        await client.ReadExactlyAsync(received, TestContext.Current.CancellationToken);
        Assert.Equal("say", Encoding.ASCII.GetString(received));
    }

    private static async Task AnswerAsync(NamedPipeServerStream server, byte[] answer)
    {
        await server.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        byte[] request = new byte[FakePageant.ListRequest.Length];
        await server.ReadExactlyAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(FakePageant.ListRequest, request);
        await server.WriteAsync(answer, TestContext.Current.CancellationToken);
    }

    private static async Task AssertListsAsync(PageantConnector connector, string comment)
    {
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(
            connector,
            cancellationToken: TestContext.Current.CancellationToken
        );

        SshAgentIdentity identity = Assert.Single(await client.GetIdentitiesAsync(TestContext.Current.CancellationToken));

        Assert.Equal(comment, identity.Comment);
        Assert.Equal(FakePageant.KeyBlob, identity.Key.Blob.ToArray());
    }

    // A pipe whose only instance has its client.
    private sealed class TakenPipe : IDisposable
    {
        private readonly NamedPipeClientStream _client;

        public TakenPipe()
        {
            Name = FakePageant.NewPipeName();
            Server = FakePageant.Serve(Name);
            _client = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous);
            _client.Connect(Limit);
            Server.WaitForConnection();
        }

        public string Name { get; }

        public NamedPipeServerStream Server { get; }

        // Completes when the next client is there.
        public Task SetFreeAsync(CancellationToken cancellationToken)
        {
            _client.Dispose();
            Server.Disconnect();
            return Server.WaitForConnectionAsync(cancellationToken);
        }

        public void Dispose()
        {
            _client.Dispose();
            Server.Dispose();
        }
    }
}

// What stands in for Pageant in these tests. Its pipes never have the suffix of this computer, by which a program that runs
// beside the tests would find them.
internal static class FakePageant
{
    public static SecurityIdentifier User { get; } = ReadUser();

    // SSH_AGENTC_REQUEST_IDENTITIES.
    public static byte[] ListRequest { get; } = [0, 0, 0, 1, 11];

    // A key of a type that nobody knows, for the agent client passes it on as well.
    public static byte[] KeyBlob { get; } = [.. WithLength("test@darkraise"u8), .. WithLength([1, 2, 3, 4])];

    public static string NewPipeName() => $"pageant.test {Guid.NewGuid()}.{NewSuffix()}";

    public static string NewSuffix() => RandomNumberGenerator.GetHexString(64, lowercase: true);

    // One instance of a pipe. Its owner is named, because in an elevated program Windows would take a group; `client` is the one
    // user who may open it. Both are the user where nothing else is said.
    public static NamedPipeServerStream Serve(string name, SecurityIdentifier? owner = null, SecurityIdentifier? client = null)
    {
        var security = new PipeSecurity();
        security.SetOwner(owner ?? User);
        security.AddAccessRule(new PipeAccessRule(client ?? User, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            name,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 4096,
            outBufferSize: 4096,
            security
        );
    }

    // A message of the agent protocol, or a string in one: the length and the bytes.
    public static byte[] WithLength(ReadOnlySpan<byte> bytes)
    {
        byte[] message = new byte[4 + bytes.Length];
        BinaryPrimitives.WriteInt32BigEndian(message, bytes.Length);
        bytes.CopyTo(message.AsSpan(4));
        return message;
    }

    // SSH_AGENT_IDENTITIES_ANSWER with one key.
    public static byte[] ListAnswer(string comment) =>
        WithLength([12, 0, 0, 0, 1, .. WithLength(KeyBlob), .. WithLength(Encoding.UTF8.GetBytes(comment))]);

    // Does what Pageant does when the window gets the name of the shared memory: takes the request out and puts the answer in its
    // place. It returns the request.
    public static byte[] Answer(string mappingName, byte[] answer)
    {
        using MemoryMappedFile mapping = MemoryMappedFile.OpenExisting(mappingName, MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewAccessor view = mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);
        byte[] length = new byte[4];
        _ = view.ReadArray(0, length, 0, length.Length);
        byte[] request = new byte[4 + BinaryPrimitives.ReadInt32BigEndian(length)];
        _ = view.ReadArray(0, request, 0, request.Length);
        view.WriteArray(0, answer, 0, answer.Length);
        return request;
    }

    private static SecurityIdentifier ReadUser()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new InvalidOperationException("The tests run as no user.");
    }
}
