using System.Diagnostics;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Editing;

// Listens on a named pipe for EditorClient helpers that git starts as GIT_EDITOR / GIT_SEQUENCE_EDITOR, and hands
// each file to the host's IGitEditor. It shares AskpassServer's listener (HelperPipeServer): one task per connection,
// current user only, and the request strings use AskpassProtocol's framing. The reply is one status byte (Answered
// or Cancelled). An editor that runs git uses a runner with Scheduler = null, since the requesting git holds its
// scheduler slot while it waits.
public sealed class EditorServer : IAsyncDisposable
{
    private readonly IGitEditor _editor;
    private readonly HelperPipeServer _pipe;

    public EditorServer(IGitEditor editor, string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        // Short: .NET puts a Unix named pipe at $TMPDIR/CoreFxPipe_<name>, and macOS caps socket paths at 104 bytes.
        _pipe = new HelperPipeServer(
            pipeName ?? $"dr-editor-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..16]}",
            this,
            HandleAsync
        );
    }

    public string PipeName => _pipe.PipeName;

    // Editing a to-do list takes as long as the user needs, so there is no limit unless the host sets one. Checked
    // against the range CancellationTokenSource.CancelAfter accepts, which would otherwise throw inside every handler.
    public TimeSpan EditTimeout
    {
        get;
        init => field = HelperPipeServer.CheckTimeout(value);
    } = Timeout.InfiniteTimeSpan;

    public void Start() => _pipe.Start();

    public ValueTask DisposeAsync() => _pipe.DisposeAsync();

    // Makes the next n instance creations fail, so a test can drive the retry path.
    internal void FailInstanceCreationForTest(int count) => _pipe.FailInstanceCreationForTest(count);

    // Shortens the wait for a request, so a test can watch a silent client being dropped.
    internal void SetRequestTimeoutForTest(TimeSpan timeout) => _pipe.RequestTimeout = timeout;

    private async Task HandleAsync(Stream server, HelperRequest received, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(EditTimeout);

        using var stopWatching = new CancellationTokenSource();
        var watcher = CancelOnDisconnectAsync(server, timeout, stopWatching.Token);
        var request = new EditorRequest(received.OperationId, received.Text, EditorProtocol.Classify(received.Text));
        bool accepted;
        try
        {
            // WaitAsync answers on timeout or shutdown even when the host's editor ignores its token.
            accepted = await _editor.EditAsync(request, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Timeout, shutdown, a helper that went away or a failing editor all mean git is told to abort. Only the
            // last is a host bug, and the helper's exit code carries no reason, so that one is traced.
            if (!(exception is OperationCanceledException && timeout.IsCancellationRequested))
                Trace.TraceWarning(
                    $"EditorServer: the host's IGitEditor failed on {request.FilePath} (operation {request.OperationId}): {exception}"
                );
            accepted = false;
        }
        await stopWatching.CancelAsync().ConfigureAwait(false);
        await watcher.ConfigureAwait(false);

        await HelperPipeServer
            .ReplyAsync(
                server,
                (stream, token) =>
                    stream.WriteAsync(new[] { accepted ? AskpassProtocol.Answered : AskpassProtocol.Cancelled }, token).AsTask(),
                HelperPipeServer.ReplyWriteTimeout
            )
            .ConfigureAwait(false);
    }

    // The helper sends nothing after its request, so this read ends only when the helper goes away: cancelling the
    // git run kills its process tree, helper included. The edit is then cancelled, so the host's editor closes
    // instead of staying open for an operation that no longer exists.
    private static async Task CancelOnDisconnectAsync(Stream server, CancellationTokenSource edit, CancellationToken stop)
    {
        try
        {
            await server.ReadAsync(new byte[1], stop).ConfigureAwait(false);
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // A broken pipe is a helper that went away too.
        }
        if (!stop.IsCancellationRequested)
            await edit.CancelAsync().ConfigureAwait(false);
    }
}
