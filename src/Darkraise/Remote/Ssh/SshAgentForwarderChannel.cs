using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

// One channel that the server has opened to the agent, from the offer to the end of both sides. It has an agent connection of
// its own, which is bound to the SSH session before a byte of the server reaches it.
//
// The requests are read one at a time, and only what lists the keys, signs or binds goes on to the agent (AgentRequests). Any
// other gets the agent's own word for no from here, so the server cannot tell the difference.
[Experimental("DRREMOTE001")]
internal static class SshAgentForwarderChannel
{
    private const int LengthSize = sizeof(uint);

    // For the connect and the binding together. A signature has no limit, because the agent may be asking its user.
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(30);

    // SSH_AGENT_FAILURE, a message of one byte.
    private static readonly byte[] Failure = [0, 0, 0, 1, 5];

    public static void RefuseUnasked(SshChannelOffer offer) =>
        offer.Refuse(SshChannelOpenFailure.AdministrativelyProhibited, "No session forwards an agent.");

    // Answers the offer and serves the channel to its end. It never throws, and gives the receiving loop its thread back at once.
    // `ended` is cancelled when no session forwards the agent any more, which closes the channel.
    public static async Task ServeAsync(
        SshChannelOffer offer,
        SshAgentConnector connector,
        ISshPacketLink link,
        CancellationToken ended
    )
    {
        Stream agent;
        try
        {
            agent = await ReachAsync(connector, link, ended).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            if (ended.IsCancellationRequested)
            {
                RefuseUnasked(offer);
                return;
            }

            SshAgentForwarderLog.NotConnected(link, error);
            offer.Refuse(SshChannelOpenFailure.ConnectFailed, "The agent cannot be reached.");
            return;
        }

        if (ended.IsCancellationRequested)
        {
            RefuseUnasked(offer);
            await CloseAsync(agent).ConfigureAwait(false);
            return;
        }

        SshChannel channel = offer.Accept();
        using CancellationTokenRegistration registration = ended.UnsafeRegister(
            static state => ((SshChannel)state!).Close(),
            channel
        );
        Task relaying = RelayAsync(channel, agent, link);

        // The server may close the channel while the agent is still asking its user, whose answer nobody wants any more then.
        await Task.WhenAny(relaying, channel.Completion).ConfigureAwait(false);
        if (relaying.Exception?.InnerException is { } failure && !channel.Completion.IsCompleted)
        {
            SshAgentForwarderLog.Broken(link, failure);
        }

        channel.Close();
        await CloseAsync(agent).ConfigureAwait(false);

        // What closing the two makes of it is of no interest.
        await relaying.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = relaying.Exception;
    }

    // An agent that is connected and has had its chance to bind the connection. Neither the connector nor its stream need look at
    // a token, for the wait does.
    private static async Task<Stream> ReachAsync(SshAgentConnector connector, ISshPacketLink link, CancellationToken ended)
    {
        using var deadline = new RemoteDeadline(ConnectLimit, RemotePhase.Connecting, endpoint: null, link.Time, ended);
        Task<Stream> connecting = ConnectAsync(connector, deadline.Token);
        Task<bool>? binding = null;
        try
        {
            Stream agent = await connecting.WaitAsync(deadline.Token).ConfigureAwait(false);
            binding = SshAgentBinding.BindAsync(
                agent,
                link.HostKeyBlob,
                link.SessionId,
                link.HostKeySignature,
                forwarding: true,
                link.Limits,
                deadline.Token
            );
            SshAgentForwarderLog.Connected(link, await binding.WaitAsync(deadline.Token).ConfigureAwait(false));
            return agent;
        }
        catch (Exception error)
        {
            _ = DiscardAsync(connecting, binding);
            if (error is OperationCanceledException cancelled && deadline.Token.IsCancellationRequested)
            {
                throw deadline.Translate(cancelled);
            }

            throw;
        }
    }

    // Yields first, so that a connector which blocks its thread holds up neither the receiving loop nor the wait for the limit.
    // One that throws before it has given a task fails like any other.
    private static async Task<Stream> ConnectAsync(SshAgentConnector connector, CancellationToken cancellationToken)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return await connector.ConnectAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The connector gave no stream.");
    }

    // Nobody waits for the agent any more. Its stream may come only now, and closing it is what ends a binding that waits.
    private static async Task DiscardAsync(Task<Stream> connecting, Task<bool>? binding)
    {
        try
        {
            await CloseAsync(await connecting.ConfigureAwait(false)).ConfigureAwait(false);
            if (binding is not null)
            {
                _ = await binding.ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // The offer is refused already, for the first thing that went wrong.
        }
    }

    // Ends in order when the server ends its requests, and with an exception when one side breaks off or breaks the protocol. It
    // takes no token: what closes the channel and the agent's stream ends it, and by then no read uses its buffers any more.
    private static async Task RelayAsync(SshChannel channel, Stream agent, ISshPacketLink link)
    {
        var server = new SshChannelStream(channel, SshStreamKind.Tunnel);
        byte[] prefix = new byte[LengthSize];
        while (true)
        {
            int length = await AgentRequests
                .ReadLengthAsync(server, prefix, link.Limits, CancellationToken.None)
                .ConfigureAwait(false);
            if (length == 0)
            {
                return;
            }

            if (!await PassOnAsync(server, agent, prefix, length, link).ConfigureAwait(false))
            {
                await server.WriteAsync(Failure, CancellationToken.None).ConfigureAwait(false);
                continue;
            }

            length = await AgentRequests
                .ReadLengthAsync(agent, prefix, link.Limits, CancellationToken.None)
                .ConfigureAwait(false);
            if (length == 0)
            {
                throw new SshAgentException("The agent hung up on a request.", SshAgentError.Unavailable);
            }

            await ReplyAsync(agent, server, prefix, length).ConfigureAwait(false);
        }
    }

    // Reads the rest of a request, whose length stands in `prefix`, and writes it to the agent in one piece, unless it is one
    // that the agent must not see. That is decided on the whole request.
    private static async Task<bool> PassOnAsync(
        SshChannelStream server,
        Stream agent,
        byte[] prefix,
        int length,
        ISshPacketLink link
    )
    {
        byte[] message = RemoteBuffers.Rent(LengthSize + length);
        try
        {
            Memory<byte> request = message.AsMemory(LengthSize, length);
            await server.ReadExactlyAsync(request, CancellationToken.None).ConfigureAwait(false);
            bool isPassedOn = AgentRequests.IsPassedOn(request.Span);
            SshAgentForwarderLog.Asked(link, message[LengthSize], isPassedOn);
            if (isPassedOn)
            {
                prefix.CopyTo(message, 0);
                await agent.WriteAsync(message.AsMemory(0, LengthSize + length), CancellationToken.None).ConfigureAwait(false);
                await agent.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }

            return isPassedOn;
        }
        finally
        {
            // The data that a key is to sign.
            RemoteBuffers.Return(message, clear: true);
        }
    }

    private static async Task ReplyAsync(Stream agent, SshChannelStream server, byte[] prefix, int length)
    {
        byte[] message = RemoteBuffers.Rent(LengthSize + length);
        try
        {
            prefix.CopyTo(message, 0);
            await agent.ReadExactlyAsync(message.AsMemory(LengthSize, length), CancellationToken.None).ConfigureAwait(false);
            await server.WriteAsync(message.AsMemory(0, LengthSize + length), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            RemoteBuffers.Return(message);
        }
    }

    // It never throws.
    private static async Task CloseAsync(Stream agent)
    {
        try
        {
            await agent.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nobody uses the stream any more, so nothing depends on how it ends.
        }
    }
}
