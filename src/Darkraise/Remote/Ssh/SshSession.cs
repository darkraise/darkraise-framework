using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

// Session channels (RFC 4254 section 6): opening one with a program in it, and what shells and commands have in common.
[Experimental("DRREMOTE001")]
internal static class SshSession
{
    // The longest name RFC 4251 section 6 allows.
    private const int MaxSignalLength = 64;

    // Opens the channel, then asks for the agent, the terminal, the variables and the program one behind the other and waits for
    // the answers only afterwards, so that a session costs two round trips whatever it is given. A command alone waits for its
    // terminal first.
    //
    // A session that does not come about has its channel closed: it would count against what the server allows, ten with OpenSSH,
    // for as long as the connection lasts.
    public static async Task<SshChannel> OpenAsync(
        ISshPacketLink link,
        SshChannelMultiplexer channels,
        SshSessionStart start,
        CancellationToken cancellationToken
    )
    {
        SshChannel channel = await channels
            .OpenAsync("session", ReadOnlyMemory<byte>.Empty, start.ErrorOutput, start.Sink, cancellationToken)
            .ConfigureAwait(false);
        var steps = new List<Task>(start.Variables.Count + 3);
        try
        {
            if (start.Agent is not null)
            {
                // Ahead of everything else, so that the program finds the agent from its start.
                string request = link.Extensions.AgentForward ? "agent-req" : "auth-agent-req@openssh.com";
                steps.Add(OfferAgentAsync(channel.RequestAsync(request, ReadOnlyMemory<byte>.Empty, cancellationToken), link));
            }

            Task? terminalStep = null;
            if (start.Terminal is { } terminal)
            {
                terminalStep = ExpectAsync(
                    channel.RequestAsync(SshSessionStart.AskForTerminal, terminal, cancellationToken),
                    "to make a terminal",
                    link
                );
                steps.Add(terminalStep);
            }

            foreach ((string name, byte[] body) in start.Variables)
            {
                steps.Add(OfferAsync(channel.RequestAsync(SshSessionStart.SetVariable, body, cancellationToken), name, link));
            }

            if (start.RunsCommand && terminalStep is not null)
            {
                await terminalStep.ConfigureAwait(false);
            }

            steps.Add(ExpectAsync(channel.RequestAsync(start.Request, start.Body, cancellationToken), start.What, link));
            foreach (Task step in steps)
            {
                await step.ConfigureAwait(false);
            }

            return channel;
        }
        catch
        {
            await channel.DisposeAsync().ConfigureAwait(false);
            _ = ObserveAsync(steps);
            throw;
        }
    }

    // The protocol has no answer to a signal, so the call ends when the request is in a packet.
    public static ValueTask SignalAsync(SshChannel channel, string signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (
            signal.Length is 0 or > MaxSignalLength
            || signal.AsSpan().ContainsAnyExceptInRange('!', '~')
            || signal.Contains(',')
            || signal.StartsWith("SIG", StringComparison.Ordinal)
        )
        {
            throw new ArgumentException(
                "A signal is named without SIG, as TERM is, by 1 to 64 printable US-ASCII characters,"
                    + " none of them a space or a comma.",
                nameof(signal)
            );
        }

        using var body = new WireBuffer();
        body.WriteText(signal);
        return channel.NotifyAsync("signal", body.Memory, cancellationToken);
    }

    private static async Task ExpectAsync(Task<bool> answer, string what, ISshPacketLink link)
    {
        if (!await answer.ConfigureAwait(false))
        {
            throw new SshChannelException($"The server refused {what}.", SshChannelError.RequestRefused, link.Endpoint);
        }
    }

    private static async Task OfferAsync(Task<bool> answer, string variable, ISshPacketLink link)
    {
        if (!await answer.ConfigureAwait(false))
        {
            RemoteDiagnostics.Log(
                link.Logger,
                LogLevel.Debug,
                $"The server {link.Endpoint} refused the variable {RemoteText.EscapeShort(variable)}."
            );
        }
    }

    // OpenSSH's server grants the first request of a connection and refuses the later ones, whose sessions reach the agent all
    // the same: it gives them the socket of the first.
    private static async Task OfferAgentAsync(Task<bool> answer, ISshPacketLink link)
    {
        if (!await answer.ConfigureAwait(false))
        {
            SshAgentForwarderLog.SessionRefused(link);
        }
    }

    // Closing the channel ended the requests that were still waiting, and nobody else looks at how.
    private static async Task ObserveAsync(List<Task> steps)
    {
        Task all = Task.WhenAll(steps);
        await all.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = all.Exception;
    }
}
