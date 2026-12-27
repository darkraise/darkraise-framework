using System.Globalization;

namespace Darkraise.Remote.Sftp.Protocol;

// How a session begins: INIT, the server's VERSION, and the question for its limits.
internal sealed partial class SftpSession
{
    // How a Unix shell ends when it does not find the program it was to start.
    private const int ProgramNotFound = 127;

    private readonly TaskCompletionSource<SftpHello> _version = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Guarded by the lock. The link is OpenAsync's to close for as long as this is set.
    private bool _isOpening;

    // The server ended the session in place of a VERSION. Written before the end, which _version brings to OpenAsync.
    private bool _hasEndedUnanswered;

    // Opens a session over the link that `open` brings for it. The session may hear from the server, and of the end, before that
    // task is done: it keeps what this means until the link is there to be closed.
    public static async Task<SftpSession> OpenAsync(
        Func<IRemoteByteSink, CancellationToken, Task<ISftpLink>> open,
        SftpSessionSettings settings,
        CancellationToken cancellationToken
    )
    {
        var session = new SftpSession(settings, hello: null);
        ISftpLink link = await open(session, cancellationToken).ConfigureAwait(false);
        try
        {
            await session.GreetAsync(link, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            session.End(e as RemoteException);
            await CloseAsync(link).ConfigureAwait(false);
            throw;
        }

        SftpLog.Opened(settings, session.Hello);
        return session;
    }

    // On the receive loop.
    internal void OnVersion(uint version, ReadOnlySpan<byte> body) =>
        _version.TrySetResult(SftpAnswers.Version(version, body, Settings.Limits, Settings.Endpoint));

    private async Task GreetAsync(ISftpLink link, CancellationToken cancellationToken)
    {
        var init = new SftpMessage(SftpMessageType.Init);
        lock (_gate)
        {
            _link = link;
            _sender.Attach(link);
            _sender.Enqueue(init, init.Seal(SftpAnswers.ProtocolVersion));
        }

        _sender.Flush();
        try
        {
            _hello = await _version.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (RemoteConnectionException) when (_hasEndedUnanswered)
        {
            throw await DescribeEndAsync(link, cancellationToken).ConfigureAwait(false);
        }

        if (_hello.Extensions.HasFlag(SftpExtensions.Limits))
        {
            _hello = await AskForLimitsAsync(_hello, cancellationToken).ConfigureAwait(false);
        }

        Task<SftpReply>? end;
        lock (_gate)
        {
            // From here on the session closes its link itself.
            _isOpening = false;
            end = _end;
        }

        if (end is not null)
        {
            await end.ConfigureAwait(false);
        }
    }

    // A server that announces its limits and then refuses to tell them is left with those of the protocol.
    private async Task<SftpHello> AskForLimitsAsync(SftpHello hello, CancellationToken cancellationToken)
    {
        SftpMessage request = new SftpMessage(SftpMessageType.Extended).Text("limits@openssh.com");
        using SftpReply reply = await CallAsync(request, SftpMessageType.ExtendedReply, cancellationToken).ConfigureAwait(false);
        return reply.Type == SftpMessageType.Status
            ? hello
            : SftpAnswers.Limits(reply.Body.Span, hello, Settings.Limits, Settings.Endpoint);
    }

    // The exit code tells a server that has no program for SFTP from one whose program has failed. It may follow the end of the
    // data by a moment.
    private async Task<RemoteConnectionException> DescribeEndAsync(ISftpLink link, CancellationToken cancellationToken)
    {
        Task<TerminalExit> completion = link.Completion;
        Task ended = completion.WaitAsync(Grace, Settings.Time, cancellationToken);
        await ended.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = ended.Exception;
        cancellationToken.ThrowIfCancellationRequested();
        TerminalExit exit = completion.IsCompletedSuccessfully ? await completion.ConfigureAwait(false) : default;
        string how = exit switch
        {
            { ExitCode: ProgramNotFound } => " It has no program for SFTP (exit code 127).",
            { ExitCode: { } code } => string.Create(CultureInfo.InvariantCulture, $" Its program ended with exit code {code}."),
            { Signal: { } signal } => $" Its program was ended by the signal {signal}.",
            _ => "",
        };
        return new RemoteConnectionException(
            $"The server ended the SFTP session before it answered.{how}",
            isTransient: false,
            Settings.Endpoint
        );
    }
}
