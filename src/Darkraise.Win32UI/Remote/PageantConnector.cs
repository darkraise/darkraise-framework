using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Principal;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Agent;

namespace Darkraise.Win32UI.Remote;

/// <summary>
/// The way to Pageant, PuTTY's SSH agent, and to every program that stands in for it, such as gpg-agent with its option
/// <c>enable-putty-support</c>.
/// </summary>
/// <remarks>
/// <para>
/// OpenSSH's agent is another one, which <see cref="SshAgentConnector.Default"/> reaches. An application that wants the keys of
/// both gives a login two methods: <c>new SshAgentAuthentication()</c> and
/// <c>new SshAgentAuthentication(new PageantConnector())</c>. An agent that does not run costs the login nothing but the time to
/// look for it.
/// </para>
/// <para>
/// Pageant is looked for anew at each connect: its named pipe first, which it has since version 0.75, then its window, which
/// every version has. Only a pipe that belongs to the user of this program is asked, and only a window whose program runs as that
/// user. That keeps other users out and nothing else: any program of the same user can stand in for Pageant.
/// </para>
/// <para>
/// Over the window a request waits for ten minutes at most, because Pageant may be asking its user for a passphrase. One that is
/// cancelled returns at once, and Pageant's question stays on the screen until the user has answered it. The window takes one
/// request of this program at a time. The others wait for their turn, and fail at once while such a question is left over from a
/// request that was cancelled.
/// </para>
/// <para>
/// A connector keeps nothing between two connects, so one serves any number of them, also at once.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class PageantConnector : SshAgentConnector
{
    // The name of the window and of its class.
    private const string WindowName = "Pageant";

    // For one try of one pipe. It is not 0, which Windows reads as the time that the maker of the pipe has set.
    private const int TryMilliseconds = 1;

    // For all pipes together, because any user can make some that keep a client waiting.
    private static readonly TimeSpan PipeLimit = TimeSpan.FromSeconds(2);

    private readonly Func<IReadOnlyList<string>> _findPipes;
    private readonly Func<nint> _findWindow;
    private readonly Func<nint, string, int> _send;

    /// <summary>Creates the connector. It looks for nothing before a connect.</summary>
    public PageantConnector()
        : this(PageantPipes.Find, static () => PageantWindow.Find(WindowName, WindowName), PageantWindow.Send) { }

    // For a test, which passes all three, so that it never meets the user's own agent: the names of the pipes to try, the window
    // or 0, and what tells the window that a request stands in the mapping of that name, with the results of PageantWindow.Send.
    internal PageantConnector(Func<IReadOnlyList<string>> findPipes, Func<nint> findWindow, Func<nint, string, int> send)
    {
        _findPipes = findPipes;
        _findWindow = findWindow;
        _send = send;
    }

    // Whose pipe is asked. Null is the user of this process at the time of a connect.
    internal SecurityIdentifier? User { get; init; }

    // Whose exchanges over the window wait for one another.
    internal PageantTurn Turn { get; init; } = PageantTurn.OfThisProcess;

    // The clock of the pipes' limit.
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Opens a connection to Pageant.</summary>
    /// <remarks>
    /// The search runs on the thread pool, never on the calling thread. It takes 2 seconds at most: that long only when each
    /// pipe with Pageant's name is busy with other programs.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the connect.</param>
    /// <returns>
    /// A stream for the messages of an SSH agent, which belongs to the caller. Over the window it takes one whole request for
    /// each answer, and it reads and writes asynchronously alone.
    /// </returns>
    /// <exception cref="RemoteConnectionException">
    /// No Pageant runs for this user. It is transient, because one may be started at any time.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public override Task<Stream> ConnectAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => FindAsync(cancellationToken), cancellationToken);

    // The pipe comes first, as in PuTTY's own programs: its server may be asked by many clients at once, and says who owns it.
    private async Task<Stream> FindAsync(CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            if (await OpenPipeAsync(cancellationToken).ConfigureAwait(false) is { } pipe)
            {
                return pipe;
            }
        }
        catch (Exception error)
        {
            // Whatever it was, the window may still be there.
            failure = error;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Only whether there is one: each exchange looks for it again.
        _ = FindWindow(failure);
        return new PageantStream(ExchangeAsync);
    }

    // The window, or a RemoteConnectionException. `failure` is what went wrong before.
    private nint FindWindow(Exception? failure = null)
    {
        nint window = 0;
        try
        {
            window = _findWindow();
        }
        catch (Exception error)
        {
            failure = error;
        }

        if (window == 0)
        {
            throw new RemoteConnectionException("No Pageant answers for this user.", isTransient: true, innerException: failure)
            {
                Phase = RemotePhase.Connecting,
            };
        }

        return window;
    }

    // Null when no pipe is the user's. Each is tried once, the one with the user's name first, before any is tried a second time:
    // others can put any number of busy pipes beside the right one.
    private async Task<NamedPipeClientStream?> OpenPipeAsync(CancellationToken cancellationToken)
    {
        long start = Time.GetTimestamp();
        SecurityIdentifier user = User ?? PageantPipes.CurrentUser();
        string own = PageantPipes.NamePrefix + Environment.UserName;
        var waiting = new Queue<string>(_findPipes().OrderBy(name => IsOf(name, own) ? 0 : 1));
        while (waiting.TryDequeue(out string? name) && Time.GetElapsedTime(start) < PipeLimit)
        {
            try
            {
                if (await OpenAsync(name, user, cancellationToken).ConfigureAwait(false) is { } pipe)
                {
                    return pipe;
                }
            }
            catch (TimeoutException)
            {
                // Every instance of it is taken, or it is gone since it was found.
                waiting.Enqueue(name);
            }
        }

        return null;
    }

    // Null when the pipe does not open or belongs to somebody else. A TimeoutException says that it may open later.
    private static async Task<NamedPipeClientStream?> OpenAsync(
        string name,
        SecurityIdentifier user,
        CancellationToken cancellationToken
    )
    {
        // At the anonymous level whoever made the pipe cannot act as the user who connects, nor learn who that is.
        // PipeOptions.CurrentUserOnly would compare the owner with that of new objects, a group in an elevated program, and
        // refuse the user's own Pageant there.
        var pipe = new NamedPipeClientStream(
            ".",
            name,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Anonymous
        );
        bool isOwn = false;
        try
        {
            await pipe.ConnectAsync(TryMilliseconds, cancellationToken).ConfigureAwait(false);
            isOwn = PageantPipes.IsOwnedBy(pipe, user);
        }
        catch (Exception error) when (error is not (OperationCanceledException or TimeoutException))
        {
            // One that cannot be opened, or does not say whose it is, is passed over.
        }
        finally
        {
            if (!isOwn)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }

        return isOwn ? pipe : null;
    }

    // Whether the name is `own` and a suffix, which holds no dot. Windows does not tell the case of a user's name apart.
    private static bool IsOf(string name, string own)
    {
        int end = name.LastIndexOf('.');
        return end > 0 && name.AsSpan(0, end).Equals(own, StringComparison.OrdinalIgnoreCase);
    }

    // On a thread of its own, which waits for as long as Pageant does, for its user to type a passphrase say. Nothing can call it
    // back: a cancelled exchange leaves it to the thread, which cleans up behind Pageant. Pageant may have been started again
    // since the last exchange, so its window is looked for each time.
    private Task<byte[]> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken cancellationToken) =>
        Turn.RunAsync(
            () =>
            {
                nint window = FindWindow();
                return PageantWindow.Exchange(request.Span, mapping => _send(window, mapping));
            },
            cancellationToken
        );
}
