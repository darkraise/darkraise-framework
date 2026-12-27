using System.Buffers.Binary;
using Darkraise.Remote;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Sftp.Transfers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-sftp-replies</c> target: two selector bytes, then what an SFTP server sends, message behind message with their
/// lengths (draft-ietf-secsh-filexfer-02). The first byte is the most bytes that reach the session at a time, 0 for all of them.
/// With an even second byte the session opens: the server's VERSION comes first, and behind it the answer about its limits, which
/// has the id 1. With an odd one the session is open, and the messages answer ten requests, whose ids are 1 to 10: OPEN, READ,
/// READDIR, REALPATH, STAT, REMOVE, the questions for a volume and for the names of two users and a group, and then an OPEN and a
/// READ that nobody waits for any more. A HANDLE for the OPEN of those two makes the session close it, with the id 11.
/// </summary>
/// <remarks>
/// Each answer is read as the client reads it, and each name in it is asked whether a local file may have it. These are findings
/// too: an answer that is not what the server sent, a name that leads out of its folder, a call that still waits when the server
/// has gone, a share of a window that does not come back, and a message of this side that is not whole or comes behind the end.
/// </remarks>
public static class RemoteSftpTarget
{
    /// <summary>The largest input run: nearly two messages of the greatest length.</summary>
    public const int MaxInputBytes = 65_536;

    // The longest message that the session takes here, which is the least that the module's limit can be set to.
    private const int LongestMessage = RemoteLimits.SmallestSftpMessageLength;

    // A listing of names with one letter: every 13 bytes of it make an entry, its attributes, and here the paths that are
    // built to look at the name. That is 1.2 MB, and a path that is no text behind it makes 1.4 MB of the longest input.
    private const long HeapCeiling = 2_097_152;

    // How much the READs ask for, and the numbers of users and groups that the question for their names holds.
    private const int DataLength = 1_000;
    private const int UserCount = 2;
    private const int GroupCount = 1;

    // The directory that the server lists, and the folder here that its names would go to. Neither has to exist.
    private const string Directory = "/srv";
    private static readonly string Folder = OperatingSystem.IsWindows() ? @"C:\fuzz\tree" : "/fuzz/tree";

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "remote-sftp-replies",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteSftpTarget.cs",
                "src/Darkraise/Remote/IRemoteByteSink.cs",
                "src/Darkraise/Remote/RemoteConnectionException.cs",
                "src/Darkraise/Remote/RemoteDiagnostics.cs",
                "src/Darkraise/Remote/TerminalExit.cs",
                "src/Darkraise/Remote/Sftp/Protocol",
                "src/Darkraise/Remote/Sftp/SftpAttributes.cs",
                "src/Darkraise/Remote/Sftp/SftpEntry.cs",
                "src/Darkraise/Remote/Sftp/SftpException.cs",
                "src/Darkraise/Remote/Sftp/SftpPath.cs",
                "src/Darkraise/Remote/Sftp/SftpVolume.cs",
                "src/Darkraise/Remote/Sftp/Transfers/SftpLocalNames.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(LongestMessage) with
            {
                HeapCeiling = HeapCeiling,
            },
            null,
            false,
            Run,
            RemoteRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length - 2 > MaxInputBytes)
        {
            return;
        }

        context.MarkIdentifyDone();
        RemoteRun.Counted(() =>
        {
            var server = new Server(input[2..], cut: input.Span[0]);
            var settings = new SftpSessionSettings(
                new RemoteEndpoint("fuzz.test", 22),
                "SSH-2.0-fuzz",
                RemoteLimits.Default with
                {
                    MaxSftpMessageLength = LongestMessage,
                },
                Logger: null,
                new Clock()
            );
            if (input.Span[1] % 2 == 0)
            {
                Open(server, settings);
            }
            else
            {
                Ask(server, settings);
            }
        });
    }

    private static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }

    // The server answers while the request is being written, so that nothing here ever has to wait.
    private static void Open(Server server, SftpSessionSettings settings)
    {
        server.AnswersRequests = true;
        Task<SftpSession> opening = SftpSession.OpenAsync(
            (sink, _) =>
            {
                server.Sink = sink;
                return Task.FromResult<ISftpLink>(server);
            },
            settings,
            CancellationToken.None
        );
        Promise(opening.IsCompleted, "The opening still waits for a server that has gone.");
        if (!opening.IsCompletedSuccessfully)
        {
            server.CheckEnd();
            throw Refusal(opening.Exception?.InnerException);
        }

        SftpSession session = opening.Result;
        SftpHello hello = session.Hello;
        Promise(
            hello.MaxReadLength is > 0 and < LongestMessage
                && hello.MaxWriteLength > 0
                && hello.MaxWriteLength < hello.MaxRequestLength
                && hello.MaxRequestLength <= LongestMessage,
            "The session has settled on lengths that no message has."
        );
        server.SendAll();
        Close(session, server);
        if (session.Completion.Exception?.InnerException is { } end and not RemoteConnectionException)
        {
            throw Refusal(end);
        }
    }

    private static void Ask(Server server, SftpSessionSettings settings)
    {
        var session = new SftpSession(
            server,
            settings,
            new SftpHello(SftpExtensions.None, DataLength, DataLength, LongestMessage)
        );
        server.Sink = session;
        var window = new SftpWindow(session);
        SftpCall[] calls =
        [
            Start(session, new SftpMessage(SftpMessageType.Open).Path("f").UInt32(1).Attributes(), SftpMessageType.Handle),
            Read(session, window),
            Start(session, new SftpMessage(SftpMessageType.ReadDir).Bytes("h"u8), SftpMessageType.Name),
            Start(session, new SftpMessage(SftpMessageType.RealPath).Path("."), SftpMessageType.Name),
            Start(session, new SftpMessage(SftpMessageType.Stat).Path("f"), SftpMessageType.Attributes),
            Start(session, new SftpMessage(SftpMessageType.Remove).Path("f"), SftpMessageType.Status),
            Start(
                session,
                new SftpMessage(SftpMessageType.Extended).Text("statvfs@openssh.com").Path("f"),
                SftpMessageType.ExtendedReply
            ),
            Start(
                session,
                new SftpMessage(SftpMessageType.Extended)
                    .Text("users-groups-by-id@openssh.com")
                    .Bytes([0, 0, 0, 0, 0, 0, 0, 1])
                    .Bytes([0, 0, 0, 0]),
                SftpMessageType.ExtendedReply
            ),
        ];
        Start(session, new SftpMessage(SftpMessageType.Open).Path("g").UInt32(1).Attributes(), SftpMessageType.Handle).Abandon();
        Read(session, window).Abandon();

        server.SendAll();
        Close(session, server);

        Exception? end = session.Completion.Exception?.InnerException;
        Exception? refusal = end is RemoteConnectionException ? null : end;
        for (int i = 0; i < calls.Length; i++)
        {
            Task<SftpReply> answer = calls[i].Answer;
            Promise(answer.IsCompleted, "A call still waits for a server that has gone.");
            if (!answer.IsCompletedSuccessfully)
            {
                Promise(
                    ReferenceEquals(answer.Exception?.InnerException, end),
                    "A call ended for another reason than its session."
                );
                continue;
            }

            using SftpReply reply = answer.Result;
            CheckBody(reply, server.FirstMessageFor((uint)i + 1));
            try
            {
                ReadAnswer(i, reply);
            }
            catch (RemoteProtocolException e)
            {
                refusal ??= e;
            }
        }

        // So much fits only when nothing is under way in the window.
        Promise(window.TryTake(int.MaxValue), "The window has not got back what the answers took of it.");
        if (refusal is not null)
        {
            throw Refusal(refusal);
        }
    }

    private static SftpCall Start(
        SftpSession session,
        SftpMessage request,
        SftpMessageType answer,
        int maxData = 0,
        SftpWindow? window = null
    )
    {
        Promise(session.TryTakePlace(), "There is no place for a request.");
        return session.Start(request, answer, maxData, window, share: maxData);
    }

    private static SftpCall Read(SftpSession session, SftpWindow window)
    {
        Promise(window.TryTake(DataLength), "There is no room in the window.");
        SftpMessage request = new SftpMessage(SftpMessageType.Read).Bytes("h"u8).UInt64(0).UInt32(DataLength);
        return Start(session, request, SftpMessageType.Data, DataLength, window);
    }

    private static void Close(SftpSession session, Server server)
    {
        session.OnEnd(null);
        Promise(session.DisposeAsync().AsTask().IsCompletedSuccessfully, "Closing the session waits.");
        Promise(session.Completion.IsCompleted, "The session has not ended with its server.");
        server.CheckEnd();
    }

    // The session ends with what its receive loop threw. When that is no refusal the session wraps it, and it is a finding.
    private static Exception Refusal(Exception? end) =>
        end is RemoteException { InnerException: null }
            ? end
            : new InvalidOperationException(
                "The session failed over an answer that it should have refused.",
                end?.InnerException ?? end
            );

    // `sent` is the message from its type on. Of a DATA only the bytes of the file arrive, whose length stands before them.
    private static void CheckBody(SftpReply reply, ReadOnlySpan<byte> sent)
    {
        ReadOnlySpan<byte> body = sent[5..];
        if (reply.Type == SftpMessageType.Data)
        {
            body = body.Slice(sizeof(uint), BinaryPrimitives.ReadInt32BigEndian(body));
            Promise(body.Length <= DataLength, "A READ got more than it asked for.");
        }

        Promise(sent[0] == (byte)reply.Type && body.SequenceEqual(reply.Body.Span), "An answer is not what the server sent.");
    }

    // `index` is the place of the request among those of Ask.
    private static void ReadAnswer(int index, SftpReply reply)
    {
        ReadOnlySpan<byte> body = reply.Body.Span;
        if (reply.Type == SftpMessageType.Status)
        {
            SftpError code = SftpAnswers.Code(body);
            Promise(code != SftpError.None || index == 5, "A success came where something was due.");
            Promise(SftpAnswers.Refusal(body, "read", "f").Reason == code, "A refusal has another reason than its STATUS.");
            return;
        }

        switch (index)
        {
            case 0:
                Promise(SftpAnswers.Handle(body).Length <= SftpAnswers.MaxHandleLength, "A handle is too long.");
                break;
            case 1:
                break;
            case 2:
                ReadListing(body);
                break;
            case 3:
                ReadPath(body);
                break;
            case 4:
                // What a server says about one file can be said about another, as a transfer does.
                new SftpMessage(SftpMessageType.SetStat)
                    .Attributes(SftpAnswers.Attributes(body))
                    .Release();
                break;
            case 6:
                _ = SftpAnswers.Volume(body);
                break;
            case 7:
                (string[] users, string[] groups) = SftpAnswers.Owners(body, UserCount, GroupCount);
                Promise(users.Length == UserCount && groups.Length == GroupCount, "There are not as many names as numbers.");
                break;
            default:
                throw new InvalidOperationException($"Request {index + 1} was answered with {reply.Type}.");
        }
    }

    private static void ReadListing(ReadOnlySpan<byte> body)
    {
        List<SftpEntry> entries = [];
        var refused = new SftpRefusedNames();
        int count = SftpAnswers.Entries(body, Directory, entries, refused);
        Promise(entries.Count + refused.Count <= count, "There are more names than the server sent.");
        foreach (SftpEntry entry in entries)
        {
            string name = entry.Name;
            Promise(name is not ("" or "." or "..") && !name.Contains('/'), "A listing has a name that no file can have.");
            Promise(entry.Path == $"{Directory}/{name}", "A name leads out of the directory it was listed in.");
            CheckLocalName(name);
        }

        if (refused.First is { } first)
        {
            CheckLocalName(first);
        }
    }

    // A path goes back to the server byte for byte, also one that is not text.
    private static void ReadPath(ReadOnlySpan<byte> body)
    {
        string path = SftpAnswers.Name(body);
        CheckLocalName(path);
        if (path.Length > 0 && !path.Contains('\0'))
        {
            var reader = new WireReader(body[sizeof(uint)..], "The NAME");
            Promise(SftpText.Encode(path, nameof(path)).AsSpan().SequenceEqual(reader.ReadString()), "A path has changed.");
        }
    }

    private static void CheckLocalName(string name)
    {
        bool isGoodOnWindows = SftpLocalNames.Refusal(name, windows: true) is null;
        bool isGoodElsewhere = SftpLocalNames.Refusal(name, windows: false) is null;
        Promise(
            !isGoodOnWindows || (isGoodElsewhere && !name.AsSpan().ContainsAny('/', '\\', ':')),
            "A name passes for Windows that is a path or a stream there."
        );

        // The client asks for the path of a name in a listing alone, and none there is longer.
        if (name.Length <= SftpAnswers.MaxNameLength && SftpLocalNames.TryResolve(Folder, name, out string? path))
        {
            Promise(
                OperatingSystem.IsWindows() ? isGoodOnWindows : isGoodElsewhere,
                "A name was refused, and got a path all the same."
            );
            Promise(Path.GetDirectoryName(Path.GetFullPath(path)) == Folder, "A name leads out of its folder.");
        }
    }

    // The server and the way to it. It sends what the input says and goes, and it looks at what this side sends.
    private sealed class Server(ReadOnlyMemory<byte> script, int cut) : ISftpLink
    {
        private int _sent;
        private bool _isClosed;

        // What is wrong with this side. The session catches what a link throws, so it is thrown at the end.
        private string? _fault;

        public IRemoteByteSink? Sink { get; set; }

        // Whether each request gets the next message in answer, and the end when that one is not there whole.
        public bool AnswersRequests { get; set; }

        public Task<TerminalExit> Completion { get; } = Task.FromResult<TerminalExit>(default);

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data)
        {
            Judge(data.Span);
            if (AnswersRequests && !TrySendNext())
            {
                Sink?.OnEnd(null);
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _fault ??= _isClosed ? "The link was closed twice." : null;
            _isClosed = true;
            return ValueTask.CompletedTask;
        }

        public void SendAll()
        {
            AnswersRequests = false;
            Send(script.Length - _sent);
        }

        public void CheckEnd()
        {
            Promise(_fault is null, _fault ?? "");
            Promise(_isClosed, "The link was left open.");
        }

        // The message that answered a request, from its type on. It is there, for the session has taken it.
        public ReadOnlySpan<byte> FirstMessageFor(uint id)
        {
            ReadOnlySpan<byte> rest = script.Span;
            while (true)
            {
                ReadOnlySpan<byte> message = rest.Slice(sizeof(uint), BinaryPrimitives.ReadInt32BigEndian(rest));
                if (BinaryPrimitives.ReadUInt32BigEndian(message[1..]) == id)
                {
                    return message;
                }

                rest = rest[(sizeof(uint) + message.Length)..];
            }
        }

        private bool TrySendNext()
        {
            ReadOnlySpan<byte> rest = script.Span[_sent..];
            bool hasLength = BinaryPrimitives.TryReadUInt32BigEndian(rest, out uint length);
            long whole = sizeof(uint) + (long)length;
            Send((int)Math.Min(rest.Length, whole));
            return hasLength && whole <= rest.Length;
        }

        private void Send(int length)
        {
            int size = cut == 0 ? int.MaxValue : cut;
            while (length > 0)
            {
                int count = Math.Min(length, size);
                ReadOnlySpan<byte> data = script.Span.Slice(_sent, count);
                _sent += count;
                length -= count;
                Sink?.OnData(data);
            }
        }

        private void Judge(ReadOnlySpan<byte> messages)
        {
            _fault ??= _isClosed ? "This side wrote behind its end." : null;
            while (!messages.IsEmpty)
            {
                int length = messages.Length < SftpMessage.HeaderSize ? 0 : BinaryPrimitives.ReadInt32BigEndian(messages);
                if (length < SftpMessage.HeaderSize - sizeof(uint) || length > messages.Length - sizeof(uint))
                {
                    _fault ??= "This side sent a message that is not whole.";
                    return;
                }

                messages = messages[(sizeof(uint) + length)..];
            }
        }
    }

    // A clock that stands still, so that a run is the same each time.
    private sealed class Clock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
