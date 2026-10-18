using System.IO.Pipes;

namespace Darkraise.Git.Credentials;

// Listens on a named pipe for AskpassClient helpers that git and ssh start, and answers each through the host's
// IGitCredentialPrompt. Every connection is served on its own task, so prompts from parallel operations do not wait
// for each other. The pipe accepts the current user only.
public sealed class AskpassServer : IAsyncDisposable
{
    private static readonly TimeSpan ResponseWriteTimeout = TimeSpan.FromSeconds(5);
    private const long MaxPromptTimeoutMilliseconds = uint.MaxValue - 1;

    private readonly IGitCredentialPrompt _prompt;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly HashSet<Task> _handlers = [];
    private Task? _acceptLoop;
    private bool _disposed;
    private int _createFailuresForTest;

    public AskpassServer(IGitCredentialPrompt prompt, string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        _prompt = prompt;
        // Short: .NET puts a Unix named pipe at $TMPDIR/CoreFxPipe_<name>, and macOS caps socket paths at 104 bytes.
        PipeName = pipeName ?? $"dr-askpass-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..16]}";
    }

    public string PipeName { get; }

    // How long one prompt may stay unanswered before the helper is told to cancel. Checked against the range
    // CancellationTokenSource.CancelAfter accepts, which would otherwise throw inside every prompt's handler.
    public TimeSpan PromptTimeout
    {
        get;
        init
        {
            if ((long)value.TotalMilliseconds is < -1 or > MaxPromptTimeoutMilliseconds)
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "Use a non-negative timeout or Timeout.InfiniteTimeSpan."
                );
            field = value;
        }
    } = TimeSpan.FromMinutes(5);

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_acceptLoop is not null)
                return;
            // The first instance exists before Start returns, so a helper started right afterwards finds the pipe.
            var first = CreateInstance();
            _acceptLoop = Task.Run(() => AcceptLoopAsync(first));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? acceptLoop;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            acceptLoop = _acceptLoop;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            if (acceptLoop is not null)
                await acceptLoop.ConfigureAwait(false);
        }
        finally
        {
            Task[] handlers;
            lock (_gate)
                handlers = [.. _handlers];
            await Task.WhenAll(handlers).ConfigureAwait(false);
            _stop.Dispose();
        }
    }

    private NamedPipeServerStream CreateInstance() =>
        new(
            PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );

    private async Task AcceptLoopAsync(NamedPipeServerStream first)
    {
        NamedPipeServerStream? next = first;
        while (true)
        {
            next ??= await CreateInstanceAsync().ConfigureAwait(false);
            if (next is null)
                return;
            var server = next;
            next = null;
            try
            {
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                return;
            }
            catch (IOException)
            {
                // A helper that connected and vanished at once; listen again.
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            // Served on its own task, and before the next instance exists: a host prompt that does blocking work
            // before returning its task must not stall this loop, and a failing creation must not delay this helper.
            Track(Task.Run(() => HandleAsync(server)));
            next = await CreateInstanceAsync().ConfigureAwait(false);
        }
    }

    // Creating an instance can fail for a while (the system's pipe or handle limits). The loop retries instead of
    // ending, because an ended loop would fail every later prompt without a trace. Null once the server stops.
    private async Task<NamedPipeServerStream?> CreateInstanceAsync()
    {
        while (true)
        {
            try
            {
                if (Interlocked.Decrement(ref _createFailuresForTest) >= 0)
                    throw new IOException("Simulated pipe creation failure.");
                return CreateInstance();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
        }
    }

    // Makes the next n instance creations fail, so a test can drive the retry path.
    internal void FailInstanceCreationForTest(int count) => Volatile.Write(ref _createFailuresForTest, count);

    private void Track(Task handler)
    {
        lock (_gate)
            _handlers.Add(handler);
        _ = handler.ContinueWith(
            static (task, state) =>
            {
                var server = (AskpassServer)state!;
                lock (server._gate)
                    server._handlers.Remove(task);
            },
            this,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private async Task HandleAsync(NamedPipeServerStream server)
    {
        await using (server.ConfigureAwait(false))
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(PromptTimeout);
                var operationId = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);
                var text = await AskpassProtocol.ReadStringAsync(server, timeout.Token).ConfigureAwait(false);

                string? answer;
                try
                {
                    // WaitAsync answers on timeout even when the host's prompt ignores its token.
                    answer = await _prompt
                        .PromptAsync(new CredentialPrompt(operationId, text, AskpassProtocol.Classify(text)), timeout.Token)
                        .WaitAsync(timeout.Token)
                        .ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Timeout, shutdown or a failing prompt all mean the helper reports a cancel.
                    answer = null;
                }

                using var write = new CancellationTokenSource(ResponseWriteTimeout);
                await server
                    .WriteAsync(new[] { answer is null ? AskpassProtocol.Cancelled : AskpassProtocol.Answered }, write.Token)
                    .ConfigureAwait(false);
                await AskpassProtocol.WriteStringAsync(server, answer ?? "", write.Token).ConfigureAwait(false);
                await server.FlushAsync(write.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A helper that went away or sent a malformed request; the server keeps serving others.
            }
        }
    }
}
