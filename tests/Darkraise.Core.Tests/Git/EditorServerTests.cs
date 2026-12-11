using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Darkraise.Git.Credentials;
using Darkraise.Git.Editing;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class EditorServerTests : IDisposable
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(2);

    // The helper has no response timeout, so every test server bounds its edits; a hang fails instead of stalling.
    private static EditorServer Server(IGitEditor editor) => new(editor) { EditTimeout = TimeSpan.FromSeconds(60) };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));

    public EditorServerTests() => Directory.CreateDirectory(_root);

    private sealed class ScriptedEditor(Func<EditorRequest, CancellationToken, Task<bool>> edit) : IGitEditor
    {
        public ConcurrentQueue<EditorRequest> Received { get; } = new();

        public Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken)
        {
            Received.Enqueue(request);
            return edit(request, cancellationToken);
        }
    }

    private sealed class RecordingTraceListener : TraceListener
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public override void Write(string? message)
        {
            if (message is not null)
                Messages.Enqueue(message);
        }

        public override void WriteLine(string? message) => Write(message);
    }

    private string File(string name, string content)
    {
        var path = Path.Combine(_root, name);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    private static Task<int> EditAsync(string pipeName, string path, string operationId = "op-1") =>
        EditorClient.RunAsync(["--darkraise-editor", path], pipeName, operationId, Connect);

    [Fact]
    public async Task An_accepted_edit_reaches_the_host_and_the_helper_succeeds()
    {
        var todo = File("git-rebase-todo", "pick 1234567 # one\n");
        var editor = new ScriptedEditor(
            async (request, token) =>
            {
                await System.IO.File.WriteAllTextAsync(request.FilePath, "drop 1234567 # one\n", token);
                return true;
            }
        );
        await using var server = Server(editor);
        server.Start();

        var exitCode = await EditAsync(server.PipeName, todo, "op-42");

        Assert.Equal(0, exitCode);
        Assert.Equal("drop 1234567 # one\n", await System.IO.File.ReadAllTextAsync(todo));
        Assert.Equal(new EditorRequest("op-42", todo, EditorRequestKind.RebaseTodo), Assert.Single(editor.Received));
    }

    [Fact]
    public async Task A_declined_or_failing_edit_makes_the_helper_fail()
    {
        var message = File("COMMIT_EDITMSG", "subject\n");
        await using var declining = Server(new ScriptedEditor((_, _) => Task.FromResult(false)));
        await using var failing = Server(
            new ScriptedEditor((_, _) => Task.FromException<bool>(new InvalidOperationException("editor failed")))
        );
        declining.Start();
        failing.Start();

        Assert.Equal(1, await EditAsync(declining.PipeName, message));
        Assert.Equal(1, await EditAsync(failing.PipeName, message));
    }

    [Fact]
    public async Task A_failing_editor_is_traced_and_a_declined_one_is_not()
    {
        var failingId = "op-fail-" + Guid.NewGuid().ToString("N");
        var decliningId = "op-decline-" + Guid.NewGuid().ToString("N");
        var message = File("COMMIT_EDITMSG", "subject\n");
        using var listener = new RecordingTraceListener();
        Trace.Listeners.Add(listener);
        try
        {
            await using var failing = Server(
                new ScriptedEditor((_, _) => Task.FromException<bool>(new InvalidOperationException("editor broke")))
            );
            await using var declining = Server(new ScriptedEditor((_, _) => Task.FromResult(false)));
            failing.Start();
            declining.Start();

            Assert.Equal(1, await EditAsync(failing.PipeName, message, failingId));
            Assert.Equal(1, await EditAsync(declining.PipeName, message, decliningId));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Contains(
            listener.Messages,
            line => line.Contains(failingId, StringComparison.Ordinal) && line.Contains("editor broke", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(listener.Messages, line => line.Contains(decliningId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_edit_timeout_outside_what_a_timer_accepts_is_rejected()
    {
        var editor = new ScriptedEditor((_, _) => Task.FromResult(true));

        Assert.Throws<ArgumentOutOfRangeException>(() => new EditorServer(editor) { EditTimeout = TimeSpan.FromSeconds(-5) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new EditorServer(editor) { EditTimeout = TimeSpan.FromDays(60) });
        await using var infinite = new EditorServer(editor) { EditTimeout = Timeout.InfiniteTimeSpan };
        await using var zero = new EditorServer(editor) { EditTimeout = TimeSpan.Zero };
        Assert.Equal(Timeout.InfiniteTimeSpan, infinite.EditTimeout);
        Assert.Equal(TimeSpan.Zero, zero.EditTimeout);
    }

    [Fact]
    public async Task A_file_git_names_for_another_purpose_reaches_the_host_as_other()
    {
        var editor = new ScriptedEditor((_, _) => Task.FromResult(true));
        await using var server = Server(editor);
        server.Start();
        var tag = File("TAG_EDITMSG", "v1.0\n");

        Assert.Equal(0, await EditAsync(server.PipeName, tag, "op-tag"));
        Assert.Equal(new EditorRequest("op-tag", tag, EditorRequestKind.Other), Assert.Single(editor.Received));
    }

    [Fact]
    public async Task Requests_from_parallel_operations_are_served_at_the_same_time()
    {
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var editor = new ScriptedEditor(
            async (_, token) =>
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    bothArrived.SetResult();
                // A server that served one request at a time would never let the second one arrive.
                await bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                return true;
            }
        );
        await using var server = Server(editor);
        server.Start();

        var first = EditAsync(server.PipeName, File("a", "a"), "op-a");
        var second = EditAsync(server.PipeName, File("b", "b"), "op-b");

        Assert.Equal(0, await first);
        Assert.Equal(0, await second);
        Assert.Equal(new[] { "op-a", "op-b" }, editor.Received.Select(request => request.OperationId).Order());
    }

    [Fact]
    public async Task An_edit_that_outlasts_the_timeout_is_cancelled()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Ignores its token and never completes, so only the server's own timeout can answer the helper.
        var editor = new ScriptedEditor(
            (_, token) =>
            {
                token.Register(() => cancelled.TrySetResult());
                return new TaskCompletionSource<bool>().Task;
            }
        );
        var server = new EditorServer(editor) { EditTimeout = TimeSpan.FromMilliseconds(300) };
        server.Start();
        var stopwatch = Stopwatch.StartNew();

        var exitCode = await EditAsync(server.PipeName, File("COMMIT_EDITMSG", "subject\n")).WaitAsync(TimeSpan.FromSeconds(10));
        var elapsed = stopwatch.Elapsed;
        // Bounded, so a server still waiting on the abandoned edit fails the test instead of hanging it.
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, exitCode);
        Assert.True(elapsed < TimeSpan.FromSeconds(10), $"took {elapsed}");
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Edits_have_no_time_limit_by_default()
    {
        await using var server = new EditorServer(new ScriptedEditor((_, _) => Task.FromResult(true)));

        Assert.Equal(Timeout.InfiniteTimeSpan, server.EditTimeout);
    }

    [Fact]
    public async Task A_helper_without_a_server_a_pipe_or_exactly_one_file_fails_quickly()
    {
        var file = File("COMMIT_EDITMSG", "subject\n");
        var stopwatch = Stopwatch.StartNew();

        var noServer = await EditAsync($"darkraise-editor-nobody-{Guid.NewGuid():N}", file);
        var noPipe = await EditorClient.RunAsync(["--darkraise-editor", file], null, "op", Connect);
        var noFile = await EditorClient.RunAsync(["--darkraise-editor"], "pipe", "op", Connect);
        var twoFiles = await EditorClient.RunAsync(["--darkraise-editor", file, file], "pipe", "op", Connect);

        Assert.Equal((1, 1, 1, 1), (noServer, noPipe, noFile, twoFiles));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_helper_started_without_the_marker_still_sends_its_file()
    {
        var editor = new ScriptedEditor((_, _) => Task.FromResult(true));
        await using var server = Server(editor);
        server.Start();
        var file = File("MERGE_MSG", "merge\n");

        var exitCode = await EditorClient.RunAsync([file], server.PipeName, "op-plain", Connect);

        Assert.Equal(0, exitCode);
        Assert.Equal(new EditorRequest("op-plain", file, EditorRequestKind.CommitMessage), Assert.Single(editor.Received));
    }

    [Fact]
    public async Task Each_server_answers_on_its_own_pipe()
    {
        var first = new ScriptedEditor((_, _) => Task.FromResult(true));
        var second = new ScriptedEditor((_, _) => Task.FromResult(false));
        await using var firstServer = Server(first);
        await using var secondServer = Server(second);
        firstServer.Start();
        secondServer.Start();
        var file = File("COMMIT_EDITMSG", "subject\n");

        Assert.NotEqual(firstServer.PipeName, secondServer.PipeName);
        Assert.Contains(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), firstServer.PipeName);
        Assert.Equal(0, await EditAsync(firstServer.PipeName, file));
        Assert.Equal(1, await EditAsync(secondServer.PipeName, file));
        Assert.Single(first.Received);
        Assert.Single(second.Received);
    }

    [Fact]
    public async Task Closing_the_server_cancels_a_pending_edit_and_refuses_later_ones()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = Server(
            new ScriptedEditor(
                async (_, token) =>
                {
                    waiting.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return true;
                }
            )
        );
        server.Start();
        var file = File("git-rebase-todo", "noop\n");
        var pending = EditAsync(server.PipeName, file);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var afterClose = await EditAsync(server.PipeName, file);

        Assert.Equal(1, await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, afterClose);
        Assert.Throws<ObjectDisposedException>(server.Start);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task A_helper_that_goes_away_cancels_its_pending_edit()
    {
        var editing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = Server(
            new ScriptedEditor(
                async (_, token) =>
                {
                    token.Register(() => cancelled.TrySetResult());
                    editing.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return true;
                }
            )
        );
        server.Start();

        // What a cancelled git run leaves behind: the runner kills the helper, so its end of the pipe closes mid-edit.
        await using (
            var helper = new NamedPipeClientStream(
                ".",
                server.PipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
            )
        )
        {
            await helper.ConnectAsync(2000);
            await AskpassProtocol.WriteStringAsync(helper, "op-gone", CancellationToken.None);
            await AskpassProtocol.WriteStringAsync(helper, File("git-rebase-todo", "noop\n"), CancellationToken.None);
            await helper.FlushAsync();
            await editing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_client_that_never_sends_its_request_is_dropped_even_without_an_edit_timeout()
    {
        var editor = new ScriptedEditor((_, _) => Task.FromResult(true));
        await using var server = new EditorServer(editor);
        server.SetRequestTimeoutForTest(TimeSpan.FromMilliseconds(300));
        server.Start();

        await using var idle = new NamedPipeClientStream(
            ".",
            server.PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await idle.ConnectAsync(2000);

        // The server closes its end once the request timeout passes; a handler waiting forever never would.
        Assert.Equal(0, await idle.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(editor.Received);
        Assert.Equal(Timeout.InfiniteTimeSpan, server.EditTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), HelperPipeServer.DefaultRequestTimeout);
    }

    [Fact]
    public async Task A_malformed_request_does_not_stop_the_server()
    {
        await using var server = Server(new ScriptedEditor((_, _) => Task.FromResult(true)));
        server.Start();
        server.Start();

        await using (var rogue = new NamedPipeClientStream(".", server.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await rogue.ConnectAsync(2000);
            await rogue.WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });
            await rogue.FlushAsync();
        }

        Assert.Equal(0, await EditAsync(server.PipeName, File("COMMIT_EDITMSG", "subject\n")));
    }

    [Trait("Category", "Timing")]
    [Fact]
    public async Task The_server_keeps_listening_after_failing_to_create_a_pipe_instance()
    {
        await using var server = Server(new ScriptedEditor((_, _) => Task.FromResult(true)));
        server.Start();
        server.FailInstanceCreationForTest(3);
        var file = File("COMMIT_EDITMSG", "subject\n");

        // The first edit uses the instance Start created; the next one needs the instance created after three failures.
        Assert.Equal(0, await EditAsync(server.PipeName, file));
        Assert.Equal(0, await EditAsync(server.PipeName, file));
    }

    [Fact]
    public void The_test_process_is_not_an_editor_helper()
    {
        Assert.False(EditorClient.IsHelperInvocation());
    }

    [Fact]
    public async Task A_timed_out_or_shut_down_edit_is_not_traced()
    {
        var timedOutId = "op-timeout-" + Guid.NewGuid().ToString("N");
        var shutDownId = "op-shutdown-" + Guid.NewGuid().ToString("N");
        var message = File("COMMIT_EDITMSG", "subject\n");
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new RecordingTraceListener();
        Trace.Listeners.Add(listener);
        try
        {
            // Ignores its token and never completes, so only the server's own timeout can answer the helper.
            await using var timingOut = new EditorServer(new ScriptedEditor((_, _) => new TaskCompletionSource<bool>().Task))
            {
                EditTimeout = TimeSpan.FromMilliseconds(300),
            };
            await using var shuttingDown = Server(
                new ScriptedEditor(
                    async (_, token) =>
                    {
                        waiting.TrySetResult();
                        await Task.Delay(Timeout.Infinite, token);
                        return true;
                    }
                )
            );
            timingOut.Start();
            shuttingDown.Start();

            Assert.Equal(1, await EditAsync(timingOut.PipeName, message, timedOutId).WaitAsync(TimeSpan.FromSeconds(10)));
            var pending = EditAsync(shuttingDown.PipeName, message, shutDownId);
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await shuttingDown.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, await pending.WaitAsync(TimeSpan.FromSeconds(10)));
            await timingOut.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.DoesNotContain(
            listener.Messages,
            line => line.Contains(timedOutId, StringComparison.Ordinal) || line.Contains(shutDownId, StringComparison.Ordinal)
        );
    }

    public void Dispose() => GitTestEnvironment.DeleteDirectory(_root);
}
