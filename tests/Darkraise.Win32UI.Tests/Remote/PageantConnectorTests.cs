using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Remote;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Tests.Remote;

// Every connector here gets its pipes and its window from the test, so none meets the Pageant of the user. Where there is a pipe,
// the clock of the 2 seconds is the test's and stands still: a slow machine changes nothing. Where there is a window, the turn is
// the test's too, because one that leaves an exchange behind makes the next ones of its turn fail.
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
                taken.Add(new TakenPipe(FakePageant.ServeWithLongWait));
            }

            string name = FakePageant.NewPipeName();
            await using NamedPipeServerStream server = FakePageant.Serve(name);
            var connector = new PageantConnector(() => [.. taken.Select(pipe => pipe.Name), name], NoWindow, NoSend)
            {
                Time = new FakeTimeProvider(),
            };

            // Neither 2 seconds for each nor the minute that the maker of each has set is over by then.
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
        using var taken = new TakenPipe(FakePageant.Serve);
        using var clock = new SearchClock();
        var connector = new PageantConnector(() => [taken.Name], NoWindow, NoSend) { Time = clock };
        Task<Stream> connecting = connector.ConnectAsync(TestContext.Current.CancellationToken);

        // At its start and before each try: the pipe was met twice while it was taken.
        await clock.IsReadAsync(4, connecting, TestContext.Current.CancellationToken);
        Assert.False(connecting.IsCompleted);
        Task accepting = taken.SetFreeAsync(TestContext.Current.CancellationToken);

        await using Stream stream = await connecting;
        await accepting;
        await AssertAreJoinedAsync(stream, taken.Server);
    }

    [Fact(Timeout = Limit)]
    public async Task Two_seconds_for_all_pipes_and_the_window_is_next()
    {
        using var one = new TakenPipe(FakePageant.Serve);
        using var other = new TakenPipe(FakePageant.Serve);
        using var clock = new SearchClock();
        bool isWindowWanted = false;
        var connector = new PageantConnector(
            () => [one.Name, other.Name],
            () =>
            {
                Volatile.Write(ref isWindowWanted, true);
                return Window;
            },
            NoSend
        )
        {
            Time = clock,
        };
        Task<Stream> connecting = connector.ConnectAsync(TestContext.Current.CancellationToken);
        await clock.IsReadAsync(1, connecting, TestContext.Current.CancellationToken);

        clock.Advance(TimeSpan.FromMilliseconds(1999));
        clock.ForgetReads();

        // The first of them may have begun before the clock was set, and both pipes are tried behind the others.
        await clock.IsReadAsync(4, connecting, TestContext.Current.CancellationToken);
        Assert.False(Volatile.Read(ref isWindowWanted));

        // The clock stands from here on: with a time for each of them the second pipe would never be given up.
        clock.Advance(TimeSpan.FromMilliseconds(1));

        await using Stream stream = await connecting;
        Assert.True(Volatile.Read(ref isWindowWanted));
        Assert.True(stream.CanWrite);
    }

    // Half a second goes by with each look at the clock, so two seconds are over after three tries, whichever pipes they were
    // for.
    [Fact(Timeout = Limit)]
    public async Task Pipes_that_stay_busy_share_the_two_seconds()
    {
        using var one = new TakenPipe(FakePageant.Serve);
        using var other = new TakenPipe(FakePageant.Serve);
        using var clock = new SearchClock { Step = TimeSpan.FromSeconds(0.5) };
        var connector = new PageantConnector(() => [one.Name, other.Name], () => Window, NoSend) { Time = clock };

        await using Stream stream = await connector.ConnectAsync(TestContext.Current.CancellationToken);

        Assert.IsNotType<NamedPipeClientStream>(stream);
        Assert.Equal(5, clock.Reads);
    }

    // The clock stands still, so a connector that tried it again would never come to the window.
    [Fact(Timeout = Limit)]
    public async Task A_pipe_that_does_not_open_is_passed_over()
    {
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(
            name,
            owner: null,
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

    // The same pipe is a stranger's to a connector that looks for another user's Pageant. No byte is sent to it.
    [Fact(Timeout = Limit)]
    public async Task Only_a_pipe_of_the_user_is_asked()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(name);
        var stranger = new PageantConnector(() => [name], () => Window, NoSend)
        {
            Time = new FakeTimeProvider(),
            User = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
        };
        var own = new PageantConnector(() => [name], NoWindow, NoSend) { Time = new FakeTimeProvider() };

        Task arriving = server.WaitForConnectionAsync(token);
        await using (Stream passedOver = await stranger.ConnectAsync(token))
        {
            Assert.IsNotType<NamedPipeClientStream>(passedOver);
        }

        await arriving;
        Assert.Equal(0, await server.ReadAsync(new byte[1], token));
        server.Disconnect();
        arriving = server.WaitForConnectionAsync(token);
        await using Stream taken = await own.ConnectAsync(token);
        await arriving;
        await AssertAreJoinedAsync(taken, server);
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
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };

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

    // An application makes one connector and keeps it, and its user starts and ends Pageant when they like.
    [Fact(Timeout = Limit)]
    public async Task One_connector_finds_a_Pageant_that_is_started_later_and_misses_one_that_has_ended()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        List<string> pipes = [];
        nint window = 0;
        var connector = new PageantConnector(
            () => [.. pipes],
            () => window,
            static (_, mapping) =>
            {
                FakePageant.Answer(mapping, FakePageant.ListAnswer("behind the window"));
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
            Time = new FakeTimeProvider(),
        };
        await Assert.ThrowsAsync<RemoteConnectionException>(() => connector.ConnectAsync(token));

        window = Window;
        await AssertListsAsync(connector, "behind the window").WaitAsync(token);

        string name = FakePageant.NewPipeName();
        await using (NamedPipeServerStream server = FakePageant.Serve(name))
        {
            pipes.Add(name);
            Task serving = AnswerAsync(server, FakePageant.ListAnswer("behind the pipe"));
            await AssertListsAsync(connector, "behind the pipe").WaitAsync(token);
            await serving;
        }

        pipes.Clear();
        window = 0;
        await Assert.ThrowsAsync<RemoteConnectionException>(() => connector.ConnectAsync(token));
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
        using var taken = new TakenPipe(FakePageant.Serve);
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
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };

        await AssertListsAsync(connector, "behind the window").WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Window, Assert.Single(windows));
        Assert.Equal(FakePageant.ListRequest, Assert.Single(requests));
    }

    // The client shows the text of the module's own exceptions, and of any other only the type.
    [Theory(Timeout = Limit)]
    [InlineData(-1, "Pageant did not answer the request.")]
    [InlineData(5, "Pageant's window refused the request (Windows error 5).")]
    [InlineData(1400, "Pageant's window is gone (Windows error 1400).")]
    [InlineData(1460, "Pageant did not answer the request in 10 minutes (Windows error 1460).")]
    [InlineData(8, "Pageant did not answer the request (Windows error 8).")]
    public async Task A_window_that_does_not_answer_is_named_by_the_client(int result, string words)
    {
        var connector = new PageantConnector(static () => [], static () => Window, (_, _) => result) { Turn = new PageantTurn() };
        await using SshAgentClient client = await SshAgentClient.ConnectAsync(
            connector,
            cancellationToken: TestContext.Current.CancellationToken
        );

        SshAgentException error = await Assert.ThrowsAsync<SshAgentException>(() =>
            client.GetIdentitiesAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(SshAgentError.Unavailable, error.Reason);
        Assert.Contains(words, error.Message, StringComparison.Ordinal);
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

                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };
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

    // Pageant may be ended and started again while a connection to it is open, and its new window has another handle.
    [Fact(Timeout = Limit)]
    public async Task The_window_is_looked_for_at_each_exchange()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        nint window = 42;
        List<nint> asked = [];
        var connector = new PageantConnector(
            static () => [],
            () => window,
            (to, mapping) =>
            {
                asked.Add(to);
                FakePageant.Answer(mapping, FakePageant.WithLength([12]));
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };
        await using Stream stream = await connector.ConnectAsync(token);
        await stream.WriteAsync(FakePageant.ListRequest, token);

        window = 43;
        await stream.WriteAsync(FakePageant.ListRequest, token);
        window = 0;
        RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            stream.WriteAsync(FakePageant.ListRequest, token).AsTask()
        );

        Assert.Equal([42, 43], asked);
        Assert.Equal("No Pageant answers for this user.", error.Message);
        Assert.True(error.IsTransient);
    }

    // The window waits for its user, for minutes maybe, and may write into the memory until it lets go.
    [Fact(Timeout = Limit)]
    public async Task A_cancelled_exchange_has_its_own_thread_and_keeps_its_memory_until_the_window_lets_go()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var held = new HeldExchange(token);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        Thread? thread = null;
        string? name = null;
        var connector = new PageantConnector(
            static () => [],
            static () => Window,
            (_, mapping) =>
            {
                thread = Thread.CurrentThread;
                name = mapping;
                held.Hold();
                FakePageant.Answer(mapping, FakePageant.WithLength([12]));
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };
        await using Stream stream = await connector.ConnectAsync(token);
        Task writing = stream.WriteAsync(FakePageant.ListRequest, cancel.Token).AsTask();
        await held.Begun;

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writing);

        Assert.False(thread!.IsThreadPoolThread);
        Assert.True(thread.IsAlive);
        MemoryMappedFile.OpenExisting(name!).Dispose();
        held.Release();
        await SerialTestPort.EventuallyAsync(() => !thread.IsAlive);
        Assert.Throws<FileNotFoundException>(() => MemoryMappedFile.OpenExisting(name!));
    }

    // A server that has the agent forwarded opens as many channels as it likes, also while Pageant asks its user.
    [Fact(Timeout = Limit)]
    public async Task A_hundred_channels_that_are_given_up_during_one_question_cost_one_thread_and_one_mapping()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using var held = new HeldExchange(token);
        var asked = new ConcurrentQueue<string>();
        var connector = new PageantConnector(
            static () => [],
            static () => Window,
            (_, mapping) =>
            {
                asked.Enqueue(mapping);
                held.Hold();
                FakePageant.Answer(mapping, FakePageant.WithLength([12]));
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };
        Stream first = await connector.ConnectAsync(token);
        Task question = first.WriteAsync(FakePageant.ListRequest, token).AsTask();
        await held.Begun;

        // Half of them wait when the first one closes, and half come after it.
        List<Stream> streams = [];
        List<Task> writes = [];
        for (int i = 0; i < 99; i++)
        {
            if (i == 50)
            {
                Assert.Single(asked);
                Assert.All(writes, static write => Assert.False(write.IsCompleted));
                await first.DisposeAsync();
                await Assert.ThrowsAsync<ObjectDisposedException>(() => question);
            }

            Stream stream = await connector.ConnectAsync(token);
            streams.Add(stream);
            writes.Add(stream.WriteAsync(FakePageant.ListRequest, token).AsTask());
        }

        foreach (Task write in writes)
        {
            RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                write.WaitAsync(TimeSpan.FromSeconds(5), token)
            );
            Assert.Equal("Pageant still waits for its user.", error.Message);
        }

        foreach (Stream stream in streams)
        {
            await stream.DisposeAsync();
        }

        Assert.Single(asked);
        held.Release();

        // The first one after the thread is back is asked, and it alone.
        await SerialTestPort.EventuallyAsync(() => IsGone(asked.First()));
        await using Stream last = await connector.ConnectAsync(token);
        await last.WriteAsync(FakePageant.ListRequest, token);
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void All_connectors_of_the_process_share_one_turn()
    {
        Assert.Same(PageantTurn.OfThisProcess, new PageantConnector().Turn);
        Assert.Same(new PageantConnector().Turn, new PageantConnector(static () => [], NoWindow, NoSend).Turn);
    }

    // Nothing of a connect or an exchange is left to the end of the program.
    [Fact(Timeout = Limit)]
    public async Task Nothing_is_left_of_a_hundred_connects_and_exchanges()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        List<Thread> threads = [];
        List<string> mappings = [];
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(name);
        var piped = new PageantConnector(() => [name], NoWindow, NoSend) { Time = new FakeTimeProvider() };
        var windowed = new PageantConnector(
            static () => [],
            static () => Window,
            (_, mapping) =>
            {
                threads.Add(Thread.CurrentThread);
                mappings.Add(mapping);
                FakePageant.Answer(mapping, FakePageant.WithLength([12]));
                return 0;
            }
        )
        {
            Turn = new PageantTurn(),
        };
        int handles = FakePageant.CountHandles();
        for (int i = 0; i < 100; i++)
        {
            Task arriving = server.WaitForConnectionAsync(token);
            await using (Stream stream = await piped.ConnectAsync(token))
            {
                await arriving;
            }

            server.Disconnect();
            await using Stream other = await windowed.ConnectAsync(token);
            await other.WriteAsync(FakePageant.ListRequest, token);
        }

        Assert.Equal(100, mappings.Count);
        Assert.All(mappings, static mapping => Assert.True(IsGone(mapping)));
        await SerialTestPort.EventuallyAsync(() => !threads.Exists(static thread => thread.IsAlive));
        threads.Clear();
        await FakePageant.AssertNoMoreHandlesAsync(handles);
    }

    private static bool IsGone(string mapping)
    {
        try
        {
            MemoryMappedFile.OpenExisting(mapping).Dispose();
            return false;
        }
        catch (FileNotFoundException)
        {
            return true;
        }
    }

    private static nint NoWindow() => 0;

    private static int NoSend(nint window, string mapping) =>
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

    // The connector asks it when its search begins and before each try of a pipe.
    private sealed class SearchClock : FakeTimeProvider, IDisposable
    {
        private readonly SemaphoreSlim _reads = new(0);

        // How much time goes by with each look at the clock.
        public TimeSpan Step { get; init; }

        public int Reads => _reads.CurrentCount;

        public override long GetTimestamp()
        {
            long now = base.GetTimestamp();
            Advance(Step);
            _reads.Release();
            return now;
        }

        public void Dispose() => _reads.Dispose();

        public void ForgetReads()
        {
            while (_reads.Wait(0)) { }
        }

        // Completes after that many reads, or when the search has ended before.
        public async Task IsReadAsync(int count, Task searching, CancellationToken cancellationToken)
        {
            for (int i = 0; i < count; i++)
            {
                await Task.WhenAny(_reads.WaitAsync(cancellationToken), searching);
            }
        }
    }

    // A pipe whose only instance has its client.
    private sealed class TakenPipe : IDisposable
    {
        private readonly NamedPipeClientStream _client;

        public TakenPipe(Func<string, NamedPipeServerStream> serve)
        {
            Name = FakePageant.NewPipeName();
            Server = serve(Name);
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

    public static NamedPipeServerStream Serve(string name) => Serve(name, owner: null);

    // One instance of a pipe whose maker lets a client that names no time of its own wait for a minute.
    public static NamedPipeServerStream ServeWithLongWait(string name)
    {
        nint pipe = NativeMethods.CreateNamedPipeW(
            @"\\.\pipe\" + name,
            NativeMethods.PIPE_ACCESS_INBOUND | NativeMethods.PIPE_ACCESS_OUTBOUND | NativeMethods.FILE_FLAG_OVERLAPPED,
            NativeMethods.PIPE_REJECT_REMOTE_CLIENTS,
            1,
            4096,
            4096,
            60_000,
            0
        );
        int error = Marshal.GetLastPInvokeError();
        return pipe != NativeMethods.INVALID_HANDLE_VALUE
            ? new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, new SafePipeHandle(pipe, true))
            : throw new Win32Exception(error);
    }

    // One instance of a pipe. Its owner is named, because in an elevated program Windows would take a group; `client` is the one
    // user who may open it. Both are the user where nothing else is said.
    public static NamedPipeServerStream Serve(string name, SecurityIdentifier? owner, SecurityIdentifier? client = null)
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

    public static int CountHandles()
    {
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

    // Fails when a hundred calls since that count have each left one. Other tests may hold up to half as many meanwhile.
    public static Task AssertNoMoreHandlesAsync(int before) =>
        SerialTestPort.EventuallyAsync(() =>
        {
            // The handle of a thread goes with its object.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return CountHandles() < before + 50;
        });

    private static SecurityIdentifier ReadUser()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new InvalidOperationException("The tests run as no user.");
    }
}
