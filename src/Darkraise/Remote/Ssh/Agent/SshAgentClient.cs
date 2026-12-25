using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Agent;

/// <summary>
/// A connection to an SSH agent, for a program that shows which keys the user has. A login needs none of this: it is given an
/// authentication method that asks the agent itself.
/// </summary>
/// <remarks>
/// <para>
/// Its members may be called from any thread. The agent answers requests in their order and does not say which one it
/// answers, so one request at a time is under way and the others wait for their turn.
/// </para>
/// <para>
/// A request that is cancelled or fails while it is under way closes the connection, because its answer may still come and
/// would be taken for the next one's. Every later call then throws an <see cref="SshAgentException"/>, and a new connect is
/// the way on. An agent that says no has answered, so the connection stays open after that.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshAgentClient : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly RemoteLimits _limits;

    // Whoever holds it owns the stream until the answer is there. It is not disposed: a call may still wait for it when the
    // client is, and it holds nothing but memory.
    private readonly SemaphoreSlim _turn = new(1, 1);

    // What ended the stream before DisposeAsync did. Only the holder of the turn reads or writes it.
    private Exception? _failure;

    private int _disposed;

    private SshAgentClient(Stream stream, RemoteLimits limits)
    {
        _stream = stream;
        _limits = limits;
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>Connects to an agent.</summary>
    /// <remarks>
    /// It has no time limit of its own: a connector that takes its time is waited for until the token is cancelled.
    /// </remarks>
    /// <param name="connector">
    /// How the agent is reached, or null for <see cref="SshAgentConnector.Default"/>. It stays the caller's.
    /// </param>
    /// <param name="limits">
    /// Caps on what the agent may send, or null for <see cref="RemoteLimits.Default"/>. Of its members
    /// <see cref="RemoteLimits.MaxAgentMessageLength"/> and <see cref="RemoteLimits.MaxAgentIdentities"/> count here.
    /// </param>
    /// <param name="cancellationToken">Cancels the connect.</param>
    /// <returns>The client, which the caller disposes.</returns>
    /// <exception cref="SshAgentException">
    /// No agent could be reached. The reason is <see cref="SshAgentError.Unavailable"/>, and what the connector threw is inside.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled, or the connector gave up by itself.</exception>
    public static async Task<SshAgentClient> ConnectAsync(
        SshAgentConnector? connector = null,
        RemoteLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        Stream stream = await SshAgentStreams
            .ConnectAsync(connector ?? SshAgentConnector.Default, cancellationToken)
            .ConfigureAwait(false);
        return Over(stream, limits ?? RemoteLimits.Default);
    }

    /// <summary>Asks which keys the agent holds.</summary>
    /// <remarks>
    /// <para>
    /// The keys come in the agent's order. A certificate stands among them by itself, with
    /// <see cref="SshAgentIdentity.Certificate"/> set. A key of a type this module cannot use is among them too, with
    /// <see cref="SshPublicKey.IsSupported"/> false; one that is no key at all is left out. A locked agent may list none.
    /// </para>
    /// <para>
    /// It has no time limit of its own: an agent that does not answer is waited for until the token is cancelled.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">
    /// Cancels the request. When it is under way already, this closes the connection.
    /// </param>
    /// <returns>The keys, or an empty list.</returns>
    /// <exception cref="SshAgentException">
    /// The agent refused, sent something that is no answer, passed a limit or is gone; or an earlier request closed the
    /// connection.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    /// <exception cref="ObjectDisposedException">The client is disposed, or was while the request was under way.</exception>
    public async Task<IReadOnlyList<SshAgentIdentity>> GetIdentitiesAsync(CancellationToken cancellationToken = default) =>
        await AskAsync(
                SshAgentMessages.WriteListRequest(),
                answer => SshAgentMessages.ReadIdentities(answer.Span, _limits),
                cancellationToken
            )
            .ConfigureAwait(false);

    // A client over a connection that was opened already, and that has read all that it had to say. The client owns the
    // stream from here on and disposes it.
    internal static SshAgentClient Over(Stream agent, RemoteLimits limits) => new(agent, limits);

    // The wire blob of a signature over the data, by the certified key when the identity is a certificate. It has no time
    // limit of its own, because the agent may be asking its user. The next key can still be tried after an SshAgentException
    // for a refusal, for a signature that is too long or of another algorithm than the one asked for (the agent has
    // answered), and for a request over the limit (nothing was sent).
    internal async Task<byte[]> SignAsync(
        SshAgentIdentity identity,
        SshSignatureAlgorithm algorithm,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        byte[] request = SshAgentMessages.WriteSignRequest(identity.Blob.Span, data.Span, algorithm, _limits);
        byte[] signature = await AskAsync(
                request,
                static answer => SshAgentMessages.ReadSignature(answer.Span),
                cancellationToken
            )
            .ConfigureAwait(false);
        SshAgentMessages.ExpectAlgorithm(signature, algorithm);
        return signature;
    }

    /// <summary>
    /// Closes the connection. A request that is under way or waits for its turn throws an <see cref="ObjectDisposedException"/>.
    /// It may be called again, and never throws.
    /// </summary>
    /// <returns>A task that completes when the connection is closed.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            await SshAgentStreams.CloseAsync(_stream).ConfigureAwait(false);
        }
    }

    // One turn: a request and its answer. A refusal is an answer that was read whole, and ends the turn as a good one does.
    // Any other failure leaves bytes of an answer on their way or shows that the two sides are out of step, so the stream is
    // closed before the turn goes on.
    private async Task<T> AskAsync<T>(byte[] request, Func<ReadOnlyMemory<byte>, T> read, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (_failure is not null)
            {
                throw new SshAgentException(
                    "The connection to the SSH agent is closed, because an earlier request was cancelled or failed.",
                    SshAgentError.Unavailable,
                    _failure
                );
            }

            // The last moment at which giving up costs nothing.
            cancellationToken.ThrowIfCancellationRequested();
            Task<T> exchange = ExchangeAsync(request, read, cancellationToken);
            try
            {
                return await exchange.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not SshAgentException { Reason: SshAgentError.Refused })
            {
                // Nothing here waits for the stream: whoever cancelled goes on at once, however long it takes to end.
                _failure = error;
                _ = SshAgentStreams.CloseAsync(_stream);
                SshAgentStreams.ObserveLater(exchange);

                // A stream fails in ways of its own when it is closed, or its token fires, under a pending read.
                ObjectDisposedException.ThrowIf(IsDisposed, this);
                cancellationToken.ThrowIfCancellationRequested();
                if (error is OperationCanceledException or SshAgentException)
                {
                    throw;
                }

                throw SshAgentStreams.Unavailable("The connection to the SSH agent broke", error);
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    // It alone awaits the stream, so its buffer goes back to the pool only when no read can write into it any more, also when
    // the caller has stopped waiting for a stream that does not look at its token.
    private async Task<T> ExchangeAsync<T>(
        byte[] request,
        Func<ReadOnlyMemory<byte>, T> read,
        CancellationToken cancellationToken
    )
    {
        await _stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        byte[] prefix = new byte[SshAgentMessages.LengthSize];
        await _stream.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);
        int length = SshAgentMessages.ReadLength(prefix, _limits);
        byte[] answer = RemoteBuffers.Rent(length);
        try
        {
            await _stream.ReadExactlyAsync(answer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            return read(answer.AsMemory(0, length));
        }
        finally
        {
            RemoteBuffers.Return(answer);
        }
    }
}
