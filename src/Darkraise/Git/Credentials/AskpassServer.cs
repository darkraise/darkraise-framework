using System.Diagnostics;
using Darkraise.Git.Execution;

namespace Darkraise.Git.Credentials;

// Listens on a named pipe for AskpassClient helpers that git and ssh start, and answers each through the host's
// IGitCredentialPrompt. Every connection is served on its own task, so prompts from parallel operations do not wait
// for each other. The pipe accepts the current user only. A prompt that runs git uses a runner with Scheduler = null,
// since the requesting git holds its scheduler slot while it waits.
public sealed class AskpassServer : IAsyncDisposable
{
    private readonly IGitCredentialPrompt _prompt;
    private readonly HelperPipeServer _pipe;

    public AskpassServer(IGitCredentialPrompt prompt, string? pipeName = null)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        _prompt = prompt;
        // Short: .NET puts a Unix named pipe at $TMPDIR/CoreFxPipe_<name>, and macOS caps socket paths at 104 bytes.
        _pipe = new HelperPipeServer(
            pipeName ?? $"dr-askpass-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..16]}",
            this,
            HandleAsync
        );
    }

    public string PipeName => _pipe.PipeName;

    // How long one prompt may stay unanswered before the helper is told to cancel. Checked against the range
    // CancellationTokenSource.CancelAfter accepts, which would otherwise throw inside every prompt's handler.
    public TimeSpan PromptTimeout
    {
        get;
        init => field = HelperPipeServer.CheckTimeout(value);
    } = TimeSpan.FromMinutes(5);

    public void Start() => _pipe.Start();

    public ValueTask DisposeAsync() => _pipe.DisposeAsync();

    // Makes the next n instance creations fail, so a test can drive the retry path.
    internal void FailInstanceCreationForTest(int count) => _pipe.FailInstanceCreationForTest(count);

    private async Task HandleAsync(Stream server, HelperRequest request, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(PromptTimeout);

        string? answer;
        try
        {
            // WaitAsync answers on timeout even when the host's prompt ignores its token.
            answer = await _prompt
                .PromptAsync(
                    new CredentialPrompt(request.OperationId, request.Text, AskpassProtocol.Classify(request.Text)),
                    timeout.Token
                )
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Timeout, shutdown or a failing prompt all mean the helper reports a cancel. Only the last is a host bug,
            // and the helper's exit code carries no reason, so that one is traced.
            if (!(exception is OperationCanceledException && timeout.IsCancellationRequested))
                Trace.TraceWarning(
                    $"AskpassServer: the host's IGitCredentialPrompt failed (operation {request.OperationId}): {exception}"
                );
            answer = null;
        }

        await HelperPipeServer
            .ReplyAsync(
                server,
                async (stream, token) =>
                {
                    await stream
                        .WriteAsync(new[] { answer is null ? AskpassProtocol.Cancelled : AskpassProtocol.Answered }, token)
                        .ConfigureAwait(false);
                    await AskpassProtocol.WriteStringAsync(stream, answer ?? "", token).ConfigureAwait(false);
                },
                HelperPipeServer.ReplyWriteTimeout
            )
            .ConfigureAwait(false);
    }
}
