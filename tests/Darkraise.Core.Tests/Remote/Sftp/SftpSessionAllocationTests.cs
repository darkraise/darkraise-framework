using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sftp;

// What a request costs beside its buffers, which are used again and again. A gigabyte is 32,768 of them.
public sealed class SftpSessionAllocationTests
{
    private const int Length = 32 * 1024;

    // A message, a call with its task, and a reply: 232 bytes where a pointer has eight.
    [Fact]
    public void A_request_costs_a_few_small_objects()
    {
        const int Requests = 1_000;
        var link = new EchoingLink();
        var session = new SftpSession(link, new SftpSessionLinkForTests().SettingsWith(), SftpSessionLinkForTests.Plain);
        link.Session = session;
        var window = new SftpWindow(session);
        Read(session, window, 100);

        Assert.InRange(AllocatedBytes.Of(() => Read(session, window, Requests)), 1, 256 * Requests);
    }

    // Everything happens on this thread, for the link answers inside the write.
    private static void Read(SftpSession session, SftpWindow window, int requests)
    {
        for (int i = 0; i < requests; i++)
        {
            if (!session.TryTakePlace() || !window.TryTake(Length))
            {
                throw new InvalidOperationException("The last request has not given back what it took.");
            }

            SftpMessage request = new SftpMessage(SftpMessageType.Read).Bytes("h"u8).UInt64((ulong)i * Length).UInt32(Length);
            SftpCall call = session.Start(request, SftpMessageType.Data, Length, window, Length);
            using SftpReply reply = call.Answer.GetAwaiter().GetResult();
            if (reply.Body.Length != Length)
            {
                throw new InvalidOperationException("The answer is not the one that was asked for.");
            }
        }
    }

    // Answers every READ with the same DATA, and allocates nothing for it.
    private sealed class EchoingLink : ISftpLink
    {
        private readonly byte[] _answer = SftpPeerMessages.Data(0, new byte[Length]);

        public SftpSession? Session { get; set; }

        public Task<TerminalExit> Completion { get; } = new TaskCompletionSource<TerminalExit>().Task;

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data)
        {
            uint id = BinaryPrimitives.ReadUInt32BigEndian(data.Span[5..]);
            BinaryPrimitives.WriteUInt32BigEndian(_answer.AsSpan(5), id);
            Session?.OnData(_answer);
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
