using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class AskpassServerTests
{
    private static readonly TimeSpan Connect = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Response = TimeSpan.FromSeconds(20);

    private sealed class ScriptedPrompt(Func<CredentialPrompt, CancellationToken, Task<string?>> answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return answer(prompt, cancellationToken);
        }
    }

    private static async Task<(int ExitCode, string Output)> AskAsync(string pipeName, string prompt, string operationId = "op-1")
    {
        using var output = new MemoryStream();
        var exitCode = await AskpassClient.RunAsync([prompt], pipeName, operationId, output, Connect, Response);
        return (exitCode, Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public async Task An_answer_reaches_the_helpers_stdout_with_the_prompt_and_operation_id()
    {
        var prompt = new ScriptedPrompt((_, _) => Task.FromResult<string?>("s3cret ✓"));
        await using var server = new AskpassServer(prompt);
        server.Start();

        var (exitCode, output) = await AskAsync(server.PipeName, "Password for 'https://example.com': ", "op-42");

        Assert.Equal(0, exitCode);
        Assert.Equal("s3cret ✓\n", output);
        Assert.Equal(
            new CredentialPrompt("op-42", "Password for 'https://example.com': ", CredentialPromptKind.Password),
            Assert.Single(prompt.Received)
        );
    }

    [Fact]
    public async Task A_cancelled_or_failing_prompt_makes_the_helper_fail()
    {
        await using var cancelling = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>(null)));
        await using var failing = new AskpassServer(
            new ScriptedPrompt((_, _) => Task.FromException<string?>(new InvalidOperationException("dialog failed")))
        );
        cancelling.Start();
        failing.Start();

        Assert.Equal((1, ""), await AskAsync(cancelling.PipeName, "Username for 'https://example.com': "));
        Assert.Equal((1, ""), await AskAsync(failing.PipeName, "Username for 'https://example.com': "));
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

    [Fact]
    public async Task A_failing_prompt_is_traced_and_a_cancelled_one_is_not()
    {
        var failingId = "op-fail-" + Guid.NewGuid().ToString("N");
        var cancellingId = "op-cancel-" + Guid.NewGuid().ToString("N");
        using var listener = new RecordingTraceListener();
        Trace.Listeners.Add(listener);
        try
        {
            await using var failing = new AskpassServer(
                new ScriptedPrompt((_, _) => Task.FromException<string?>(new InvalidOperationException("dialog broke")))
            );
            await using var cancelling = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>(null)));
            failing.Start();
            cancelling.Start();

            Assert.Equal((1, ""), await AskAsync(failing.PipeName, "Username for 'https://example.com': ", failingId));
            Assert.Equal((1, ""), await AskAsync(cancelling.PipeName, "Username for 'https://example.com': ", cancellingId));
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Contains(
            listener.Messages,
            line => line.Contains(failingId, StringComparison.Ordinal) && line.Contains("dialog broke", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(listener.Messages, line => line.Contains(cancellingId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Prompts_from_parallel_operations_are_served_at_the_same_time()
    {
        var bothArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var prompt = new ScriptedPrompt(
            async (request, token) =>
            {
                if (Interlocked.Increment(ref arrived) == 2)
                    bothArrived.SetResult();
                // A server that served one prompt at a time would never let the second one arrive.
                await bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                return "answer for " + request.OperationId;
            }
        );
        await using var server = new AskpassServer(prompt);
        server.Start();

        var first = AskAsync(server.PipeName, "Username for 'https://a': ", "op-a");
        var second = AskAsync(server.PipeName, "Username for 'https://b': ", "op-b");

        Assert.Equal((0, "answer for op-a\n"), await first);
        Assert.Equal((0, "answer for op-b\n"), await second);
    }

    [Fact]
    public async Task A_prompt_that_blocks_before_returning_does_not_stall_other_prompts()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        // Blocks the calling thread before it returns its task, as a host that does synchronous work first would.
        var prompt = new ScriptedPrompt(
            (request, _) =>
            {
                if (request.OperationId == "op-block")
                {
                    arrived.TrySetResult();
                    release.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
                }
                return Task.FromResult<string?>("answer for " + request.OperationId);
            }
        );
        await using var server = new AskpassServer(prompt);
        server.Start();

        var blocked = AskAsync(server.PipeName, "Username: ", "op-block");
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(
            (0, "answer for op-free\n"),
            await AskAsync(server.PipeName, "Username: ", "op-free").WaitAsync(TimeSpan.FromSeconds(10))
        );
        release.Set();
        Assert.Equal((0, "answer for op-block\n"), await blocked.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task An_unanswered_prompt_times_out_as_a_cancel()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Ignores its token and never completes, so only the server's own timeout can answer the helper.
        var prompt = new ScriptedPrompt(
            (_, token) =>
            {
                token.Register(() => cancelled.TrySetResult());
                return new TaskCompletionSource<string?>().Task;
            }
        );
        var server = new AskpassServer(prompt) { PromptTimeout = TimeSpan.FromMilliseconds(300) };
        server.Start();
        var stopwatch = Stopwatch.StartNew();

        var (exitCode, output) = await AskAsync(server.PipeName, "Password for 'https://example.com': ");
        var elapsed = stopwatch.Elapsed;
        // Bounded, so a server still waiting on the abandoned prompt fails the test instead of hanging it.
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((1, ""), (exitCode, output));
        Assert.True(elapsed < TimeSpan.FromSeconds(10), $"took {elapsed}");
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_helper_with_no_server_fails_quickly()
    {
        var stopwatch = Stopwatch.StartNew();

        var (exitCode, _) = await AskAsync($"dr-askpass-none-{Guid.NewGuid().ToString("N")[..16]}", "Username: ");
        using var output = new MemoryStream();
        var noVariable = await AskpassClient.RunAsync(["Username: "], null, "op", output, Connect, Response);

        Assert.Equal(1, exitCode);
        Assert.Equal(1, noVariable);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task A_negative_connect_timeout_fails_the_helper_instead_of_throwing()
    {
        using var output = new MemoryStream();

        var exitCode = await AskpassClient.RunAsync(
            ["Username: "],
            $"dr-askpass-none-{Guid.NewGuid().ToString("N")[..16]}",
            "op",
            output,
            TimeSpan.FromSeconds(-5),
            Response
        );

        Assert.Equal(1, exitCode);
    }

    [Fact]
    public async Task Each_server_answers_on_its_own_pipe()
    {
        await using var first = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("first")));
        await using var second = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("second")));
        first.Start();
        second.Start();

        Assert.NotEqual(first.PipeName, second.PipeName);
        Assert.Contains(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), first.PipeName);
        Assert.Equal((0, "first\n"), await AskAsync(first.PipeName, "Username: "));
        Assert.Equal((0, "second\n"), await AskAsync(second.PipeName, "Username: "));
    }

    [Fact]
    public async Task Closing_the_server_cancels_a_pending_prompt_and_refuses_later_ones()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new AskpassServer(
            new ScriptedPrompt(
                async (_, token) =>
                {
                    waiting.TrySetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return "never";
                }
            )
        );
        server.Start();
        var pending = AskAsync(server.PipeName, "Password: ");
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var afterClose = await AskAsync(server.PipeName, "Password: ");

        Assert.Equal((1, ""), await pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal((1, ""), afterClose);
        Assert.Throws<ObjectDisposedException>(server.Start);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task A_helper_that_never_reads_its_answer_does_not_hang_disposal()
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Large enough that the write blocks whatever the operating system buffers, and still under MaxStringBytes.
        var server = new AskpassServer(
            new ScriptedPrompt(
                (_, _) =>
                {
                    received.TrySetResult();
                    return Task.FromResult<string?>(new string('x', 60_000));
                }
            )
        );
        server.Start();

        await using var client = new NamedPipeClientStream(
            ".",
            server.PipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await client.ConnectAsync(2000);
        using (var request = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            await AskpassProtocol.WriteStringAsync(client, "op-stuck", request.Token);
            await AskpassProtocol.WriteStringAsync(client, "Password: ", request.Token);
            await client.FlushAsync(request.Token);
        }
        await received.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The client stays open and never reads, so only the server's own write limit lets disposal finish.
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task A_malformed_request_does_not_stop_the_server()
    {
        await using var server = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("still here")));
        server.Start();
        server.Start();

        await using (var rogue = new NamedPipeClientStream(".", server.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
        {
            await rogue.ConnectAsync(2000);
            await rogue.WriteAsync(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F });
            await rogue.FlushAsync();
        }

        Assert.Equal((0, "still here\n"), await AskAsync(server.PipeName, "Username: "));
    }

    [Trait("Category", "Timing")]
    [Fact]
    public async Task A_failing_pipe_creation_is_retried_rather_than_ending_the_server()
    {
        await using var server = new AskpassServer(new ScriptedPrompt((_, _) => Task.FromResult<string?>("answer")));
        server.Start();
        server.FailInstanceCreationForTest(3);

        // The first prompt uses the instance Start created; the next one needs the instance created after three failures.
        Assert.Equal((0, "answer\n"), await AskAsync(server.PipeName, "Username: "));
        Assert.Equal((0, "answer\n"), await AskAsync(server.PipeName, "Username: "));
    }

    [Fact]
    public async Task A_prompt_timeout_outside_what_a_timer_accepts_is_rejected()
    {
        var prompt = new ScriptedPrompt((_, _) => Task.FromResult<string?>("answer"));

        Assert.Throws<ArgumentOutOfRangeException>(() => new AskpassServer(prompt) { PromptTimeout = TimeSpan.FromSeconds(-5) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new AskpassServer(prompt) { PromptTimeout = TimeSpan.FromDays(60) });
        await using var infinite = new AskpassServer(prompt) { PromptTimeout = Timeout.InfiniteTimeSpan };
        await using var zero = new AskpassServer(prompt) { PromptTimeout = TimeSpan.Zero };
        Assert.Equal(Timeout.InfiniteTimeSpan, infinite.PromptTimeout);
        Assert.Equal(TimeSpan.Zero, zero.PromptTimeout);
    }

    [Fact]
    public void The_test_process_is_not_a_helper()
    {
        Assert.False(AskpassClient.IsHelperInvocation());
    }

    [Fact]
    public void A_helper_needs_the_pipe_variable_and_a_prompt_that_is_not_the_editor_marker()
    {
        Assert.True(AskpassClient.IsHelperInvocation("pipe-1", ["host.exe", "Password for 'https://example.com': "]));
        Assert.False(AskpassClient.IsHelperInvocation("pipe-1", ["host.exe"]));
        Assert.False(AskpassClient.IsHelperInvocation("pipe-1", ["host.exe", GitEnvironment.EditorArgument, "COMMIT_EDITMSG"]));
        Assert.False(AskpassClient.IsHelperInvocation(null, ["host.exe", "Password: "]));
        Assert.False(AskpassClient.IsHelperInvocation("", ["host.exe", "Password: "]));
    }
}
