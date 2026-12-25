using System.Buffers.Binary;
using System.Net;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-forwarding-requests</c> target: a selector byte, then what others send to a forward. <c>selector % 6</c>
/// picks who does. 0 and 1 are a program that asks a dynamic forward for a connection in SOCKS5 (RFC 1928), read as it wants
/// to be read and a byte at a time. 2, 3 and 4 are a server: the fields of a channel for a TCP forward, those of one for a
/// socket, and its answer to a request for port 0. 5 is a server too, which asks a forwarded agent (RFC 9987), each message
/// with its length in front.
/// </summary>
/// <remarks>
/// These are findings too: a target that is not the one the program named, or a byte taken from behind its request; an answer
/// that is none of SOCKS5; a character in a shown text that a terminal or a log would obey; and a request that reaches the
/// agent although it does more than list the keys, sign, or name one of two extensions.
/// </remarks>
public static class RemoteForwardingTarget
{
    /// <summary>The largest input run: every message here is one of a few hundred bytes, but for texts of any length.</summary>
    public const int MaxInputBytes = 65_536;

    // MaxAgentMessageLength of a run, well below its default, so that an input can pass it.
    private const int Limit = 16_384;

    // The most goes to the longest field when no byte of it is part of a text: 2.2 MB, measured in Debug and in Release. A Debug
    // build also makes an object for each call of an asynchronous method, 1.4 MB for an input of requests of one byte.
    private const long MaxHeap = 3 * 1024 * 1024;

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-forwarding-requests",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteForwardingTarget.cs",
                "src/Darkraise/Remote/Ssh/Forwarding/AgentRequests.cs",
                "src/Darkraise/Remote/Ssh/Forwarding/ForwardMessages.cs",
                "src/Darkraise/Remote/Ssh/Forwarding/Socks5Handshake.cs",
                "src/Darkraise/Remote/Ssh/Forwarding/SshForwardAddress.cs",
                "src/Darkraise/Remote/Ssh/Forwarding/SshForwardError.cs",
                "src/Darkraise/Remote/Ssh/Forwarding/SshForwardException.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(Limit) with
            {
                HeapCeiling = MaxHeap,
            },
            null,
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() =>
        {
            ReadOnlyMemory<byte> sent = input[1..];
            switch (input.Span[0] % 6)
            {
                case 0:
                    ShakeHands(sent, int.MaxValue, context.CancellationToken);
                    break;
                case 1:
                    ShakeHands(sent, 1, context.CancellationToken);
                    break;
                case 2:
                    ReadTcpIp(sent.Span);
                    break;
                case 3:
                    _ = ForwardMessages.ReadStreamLocal(sent.Span, endpoint: null);
                    break;
                case 4:
                    ReadPort(sent.Span);
                    break;
                default:
                    AskAgentAsync(sent, context.CancellationToken).GetAwaiter().GetResult();
                    break;
            }
        });
    }

    private static void ShakeHands(ReadOnlyMemory<byte> sent, int readSize, CancellationToken cancellationToken)
    {
        var program = new Arriving(sent, readSize);
        SshForwardAddress target;
        try
        {
            target = Socks5Handshake.ReadRequestAsync(program, cancellationToken).GetAwaiter().GetResult();
        }
        catch (EndOfStreamException) when (program.HasEnded)
        {
            // The program has left. The same exception while there is more to read would be a finding.
            return;
        }
        catch (SshForwardException e)
        {
            RequireShown(e.Message);
            if (e.Reason != SshForwardError.UnusableRequest || e.IsTransient || !IsRefusal(program.Heard, sent.Span[0]))
            {
                throw new InvalidOperationException("The handshake refuses a request in a way that is none of its own.", e);
            }

            throw;
        }

        if (program.Heard is not [5, 0] || !IsConnectTo(target, sent.Span[..program.Taken]))
        {
            throw new InvalidOperationException("The handshake takes a request for another one than the program sent.");
        }
    }

    // Nothing for another protocol, that no login is acceptable, or a reply that names what is wrong.
    private static bool IsRefusal(ReadOnlySpan<byte> heard, byte first) =>
        heard switch
        {
            [] => first != 5,
            [5, 0xFF] => true,
            [5, 0, 5, 1 or 7 or 8, 0, 1, 0, 0, 0, 0, 0, 0] => true,
            _ => false,
        };

    // Reads once more what was taken: a greeting that offers to go without a login, then a CONNECT, and not a byte more.
    private static bool IsConnectTo(SshForwardAddress target, ReadOnlySpan<byte> taken)
    {
        int greeting = 2 + taken[1];
        ReadOnlySpan<byte> request = taken[greeting..];
        ReadOnlySpan<byte> address = request[4..^2];
        if (taken[0] != 5 || !taken[2..greeting].Contains((byte)0) || request is not [5, 1, 0, ..])
        {
            return false;
        }

        // An endpoint refuses the host that a forward may not pass on.
        var endpoint = new RemoteEndpoint(target.Host ?? "", target.Port);
        bool isAddress = request[3] switch
        {
            1 => address.Length == 4,
            3 => address.Length == 1 + address[0],
            4 => address.Length == 16,
            _ => false,
        };
        return isAddress
            && endpoint.Port == BinaryPrimitives.ReadUInt16BigEndian(request[^2..])
            && (
                request[3] == 3
                    ? Encoding.ASCII.GetString(address[1..]).Trim('[', ']') == endpoint.Host
                    : IPAddress.Parse(endpoint.Host).GetAddressBytes().AsSpan().SequenceEqual(address)
            );
    }

    private static void ReadTcpIp(ReadOnlySpan<byte> extra)
    {
        (_, int port, string originator) = ForwardMessages.ReadTcpIp(extra, endpoint: null);
        RequireShown(originator);
        if (port is < 0 or > IPEndPoint.MaxPort)
        {
            throw new InvalidOperationException("The reader returns a port that is none.");
        }
    }

    private static void ReadPort(ReadOnlySpan<byte> reply)
    {
        int port = ForwardMessages.ReadPort(reply, endpoint: null);
        if (
            port is < 1 or > IPEndPoint.MaxPort
            || reply.Length != sizeof(int)
            || port != BinaryPrimitives.ReadInt32BigEndian(reply)
        )
        {
            throw new InvalidOperationException("The reader returns another port than the server chose.");
        }
    }

    // Reads the requests as the forwarder of an agent does, over a stream that completes every read at once.
    private static async Task AskAgentAsync(ReadOnlyMemory<byte> sent, CancellationToken cancellationToken)
    {
        var limits = new RemoteLimits { MaxAgentMessageLength = Limit };
        var channel = new Arriving(sent, int.MaxValue);
        byte[] prefix = new byte[sizeof(int)];
        while (true)
        {
            int length = await AgentRequests.ReadLengthAsync(channel, prefix, limits, cancellationToken);
            if (length == 0 ? !channel.HasEnded : length is < 0 or > Limit)
            {
                throw new InvalidOperationException("The reader returns the length of no request.");
            }

            if (length == 0)
            {
                return;
            }

            byte[] rented = RemoteBuffers.Rent(length);
            try
            {
                Memory<byte> request = rented.AsMemory(0, length);
                int count = await channel.ReadAtLeastAsync(request, length, throwOnEndOfStream: false, cancellationToken);
                if (count < length)
                {
                    return;
                }

                if (AgentRequests.IsPassedOn(request.Span) != IsHarmless(request.Span))
                {
                    throw new InvalidOperationException("The filter lets another request through, or holds one back.");
                }
            }
            finally
            {
                RemoteBuffers.Return(rented);
            }
        }
    }

    // What an agent would make of the request: 11 lists the keys, 13 signs, and 27 is an extension with its name behind a length.
    private static bool IsHarmless(ReadOnlySpan<byte> request)
    {
        if (request[0] != 27 || request.Length < 5)
        {
            return request[0] is 11 or 13;
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(request[1..]);
        ReadOnlySpan<byte> rest = request[5..];
        return length <= rest.Length && Encoding.Latin1.GetString(rest[..(int)length]) is "session-bind@openssh.com" or "query";
    }

    private static void RequireShown(string text)
    {
        foreach (char c in text)
        {
            if (c != '\\' && RemoteText.IsEscaped(c))
            {
                throw new InvalidOperationException("A text that is shown holds a character that is obeyed.");
            }
        }
    }

    // What the other side has sent, `readSize` bytes at most for each read, and what it hears. Every read and write is complete
    // when it returns, so whoever awaits them stays on the thread of the run.
    private sealed class Arriving(ReadOnlyMemory<byte> sent, int readSize) : Stream
    {
        private readonly List<byte> _heard = [];

        public byte[] Heard => [.. _heard];

        public int Taken { get; private set; }

        // Whether a read has found nothing any more.
        public bool HasEnded { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<int>(cancellationToken);
            }

            int count = Math.Min(Math.Min(buffer.Length, readSize), sent.Length - Taken);
            sent.Slice(Taken, count).CopyTo(buffer);
            Taken += count;
            HasEnded |= count == 0 && !buffer.IsEmpty;
            return ValueTask.FromResult(count);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _heard.AddRange(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
