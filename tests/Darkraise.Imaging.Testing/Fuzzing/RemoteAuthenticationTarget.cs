using System.Buffers.Binary;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-authentication-messages</c> target: a selector byte, then what an SSH server says during a login (RFC
/// 4252, RFC 4256). Two bytes stand in front of each message: the lower 15 bits are its length, and the highest bit says that
/// the next message follows at once, before the client has said anything more. <c>selector % 4</c> picks the client's methods:
/// 0 is a password that it may change, 1 keyboard-interactive, 2 two Ed25519 keys, 3 all of them. <c>selector / 4 % 2</c> is 1
/// for a client that shows banners.
/// </summary>
/// <remarks>
/// These are findings too: a login that waits although the server has hung up; one that hands the link on without a success, or
/// does not with one; a signature for a key that the server has not just said it would take; a key that is offered again after
/// the server has accepted it; and another number of answers than there were prompts.
/// </remarks>
public static class RemoteAuthenticationTarget
{
    /// <summary>The largest input run: a login takes a few dozen messages, most of them short.</summary>
    public const int MaxInputBytes = 65_536;

    // An answer is copied into a buffer that doubles until it holds the longest message, of 32,767 bytes.
    private const long MaxRequest = 32_768;

    // The most heap goes to questions: a prompt takes five bytes of input and makes a prompt, a secret and their lists here,
    // and a login answers thousands of them. That is 2.3 MB for requests that are full of empty prompts.
    private const long MaxHeap = 8 * 1024 * 1024;

    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-authentication-messages",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteAuthenticationTarget.cs",
                "src/Darkraise/Remote/AsyncSignal.cs",
                "src/Darkraise/Remote/RemoteAuthenticationException.cs",
                "src/Darkraise/Remote/RemoteConnectionException.cs",
                "src/Darkraise/Remote/RemoteDeadline.cs",
                "src/Darkraise/Remote/RemoteDiagnostics.cs",
                "src/Darkraise/Remote/RemoteSecret.cs",
                "src/Darkraise/Remote/Ssh/Authentication",
                "src/Darkraise/Remote/Ssh/Keys",
                "src/Darkraise/Remote/Ssh/Transport/SshAlgorithms.cs",
                "src/Darkraise/Remote/Ssh/Transport/SshMessage.cs",
                "src/Darkraise/Remote/Ssh/Transport/SshServerExtensions.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Point.cs",
                "src/Darkraise/Remote/Cryptography/Ed25519Scalar.cs",
                "src/Darkraise/Remote/Cryptography/Field25519.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest) with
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
        RemoteRun.Counted(() => LogIn(input.Span[0], input[1..], context.CancellationToken));
    }

    // The link plays the server inside RequestSend and the callbacks run where they are asked, so the login is over, one way or
    // the other, when it returns its task.
    private static void LogIn(byte selector, ReadOnlyMemory<byte> script, CancellationToken cancellationToken)
    {
        using var password = new RemoteSecret("password"u8);
        using SshPrivateKey first = SshPrivateKey.FromEd25519(Seed(1), "");
        using SshPrivateKey second = SshPrivateKey.FromEd25519(Seed(2), "");
        var byPassword = new SshPasswordAuthentication(password)
        {
            ChangePassword = static (_, _) => ValueTask.FromResult<RemoteSecret?>(new RemoteSecret("changed"u8)),
        };
        var byAnswers = new SshKeyboardInteractiveAuthentication(static (request, _) => ValueTask.FromResult(AnswersTo(request)));
        var byKeys = new SshPublicKeyAuthentication(first, second);
        SshAuthenticationMethod[] methods = (selector % 4) switch
        {
            0 => [byPassword],
            1 => [byAnswers],
            2 => [byKeys],
            _ => [byAnswers, byPassword, byKeys],
        };
        var options = new SshAuthenticationOptions
        {
            UserName = "user",
            Methods = methods,
            RoundTripTimeout = Timeout.InfiniteTimeSpan,
            Banner = selector / 4 % 2 == 1 ? static _ => { } : null,
            Scheduler = new InlineScheduler(),
        };
        var link = new ScriptedLink(script, new RemoteLimits { MaxBannerLength = 4_096 });
        var next = new NextLayer();

        Task<SshAuthenticationResult> login = SshAuthenticator.AuthenticateAsync(link, options, next, cancellationToken);

        if (!login.IsCompleted)
        {
            throw new InvalidOperationException("The login waits for a server that has hung up.");
        }

        bool isHandedOn = ReferenceEquals(link.Handler, next);
        if (isHandedOn != login.IsCompletedSuccessfully)
        {
            throw new InvalidOperationException("The login has handed the link on without a success, or not with one.");
        }

        string method = login.GetAwaiter().GetResult().Method;
        if (method != link.LastMethod)
        {
            throw new InvalidOperationException("The login names another method than the one that succeeded.");
        }
    }

    private static byte[] Seed(byte value)
    {
        byte[] seed = new byte[32];
        Array.Fill(seed, value);
        return seed;
    }

    private static IReadOnlyList<RemoteSecret>? AnswersTo(SshInteractiveRequest request) =>
        [.. request.Prompts.Select(static _ => new RemoteSecret("answer"u8))];

    // Plays the input as the server, on the thread of the login, and looks at what the client says.
    private sealed class ScriptedLink(ReadOnlyMemory<byte> script, RemoteLimits limits) : ISshPacketLink
    {
        private const int HeaderSize = 2;
        private const int FollowedAtOnce = 0x8000;

        private readonly byte[] _message = new byte[32_777];
        private readonly HashSet<string> _acceptedKeys = [];

        // What is left of the input, the last message that was an answer, and the key of the last signed request, if that is
        // what the client has said last.
        private ReadOnlyMemory<byte> _rest = script;
        private ReadOnlyMemory<byte> _answer;
        private string? _signedKey;

        private RemoteException? _cause;
        private bool _isClosed;

        public ISshPacketHandler? Handler { get; private set; }

        // The method of the client's last request.
        public string LastMethod { get; private set; } = "";

        public ReadOnlyMemory<byte> SessionId { get; } = new byte[32];

        public RemoteEndpoint Endpoint { get; } = new("server.example", 22);

        public RemoteLimits Limits { get; } = limits;

        public SshAlgorithms Algorithms => SshAlgorithms.Modern;

        public ISimpleLogger? Logger => null;

        public TimeProvider Time => TimeProvider.System;

        public SshServerExtensions Extensions => SshServerExtensions.None;

        public int MaxPayloadLength => _message.Length;

        public Task Closed => Task.CompletedTask;

        public void Attach(ISshPacketHandler handler)
        {
            Handler = handler;
            if (_isClosed)
            {
                handler.OnClosed(_cause);
            }
        }

        public void RequestSend()
        {
            while (!_isClosed)
            {
                int length = Handler!.TakePacket(_message);
                if (length == 0)
                {
                    return;
                }

                Look(_message.AsSpan(0, length));
                Answer();
            }
        }

        public void Abort(RemoteException cause)
        {
            _cause ??= cause;
            _isClosed = true;
        }

        // Delivers messages up to one that answers the client, and behind it those that follow at once. The server hangs up
        // where the input ends.
        private void Answer()
        {
            bool isAnswered = false;
            while (!_isClosed)
            {
                if (_rest.Length <= HeaderSize)
                {
                    Close(new RemoteConnectionException("The server has hung up.", isTransient: true, Endpoint));
                    return;
                }

                int header = BinaryPrimitives.ReadUInt16BigEndian(_rest.Span);
                int length = Math.Min(header & ~FollowedAtOnce, _rest.Length - HeaderSize);
                ReadOnlyMemory<byte> payload = _rest.Slice(HeaderSize, length);
                _rest = _rest[(HeaderSize + length)..];
                if (length > 0)
                {
                    isAnswered |= Deliver(payload);
                }

                if (isAnswered && (header & FollowedAtOnce) == 0)
                {
                    return;
                }
            }
        }

        // Returns whether the message is an answer. What leaves the handler ends the link, as on a real one.
        private bool Deliver(ReadOnlyMemory<byte> payload)
        {
            try
            {
                Handler!.OnPacket(payload.Span);
            }
            catch (RemoteException e)
            {
                Close(e);
                return true;
            }

            byte number = payload.Span[0];
            if (
                number
                is not (
                    SshMessage.ServiceAccept
                    or >= SshMessage.UserAuthFailure
                    and <= SshMessage.UserAuthSuccess
                    or SshMessage.UserAuthReply60
                )
            )
            {
                return false;
            }

            // The last byte of a USERAUTH_FAILURE is the partial success.
            if (_signedKey is not null && number == SshMessage.UserAuthFailure && payload.Span[^1] != 0)
            {
                _acceptedKeys.Add(_signedKey);
            }

            _answer = payload;
            return true;
        }

        private void Close(RemoteException cause)
        {
            _cause = cause;
            _isClosed = true;
            Handler!.OnClosed(cause);
        }

        // The client's messages are its own, so whatever is wrong with one is a finding and no refusal.
        private void Look(ReadOnlySpan<byte> message)
        {
            try
            {
                var reader = new WireReader(message, "the client's message");
                _signedKey = null;
                switch (reader.ReadByte())
                {
                    case SshMessage.ServiceRequest:
                        _ = reader.ReadString();
                        break;
                    case SshMessage.UserAuthRequest:
                        LookAtRequest(ref reader);
                        break;
                    case SshMessage.UserAuthInfoResponse:
                        uint answers = reader.ReadUInt32();
                        if (answers != PromptsOf(_answer.Span))
                        {
                            throw new InvalidOperationException(
                                "The client sends another number of answers than it was asked for."
                            );
                        }

                        for (; answers > 0; answers--)
                        {
                            _ = reader.ReadString();
                        }

                        break;
                    default:
                        throw new InvalidOperationException("The client sends a message that no login has.");
                }

                reader.ExpectEnd();
            }
            catch (RemoteException e)
            {
                throw new InvalidOperationException("The client sends a message that is not whole.", e);
            }
        }

        private void LookAtRequest(ref WireReader reader)
        {
            _ = reader.ReadString();
            _ = reader.ReadString();
            LastMethod = reader.ReadText();
            switch (LastMethod)
            {
                case "none":
                    break;
                case "password":
                    if (reader.ReadBoolean())
                    {
                        _ = reader.ReadString();
                    }

                    _ = reader.ReadString();
                    break;
                case "publickey":
                    LookAtKey(ref reader);
                    break;
                default:
                    _ = reader.ReadString();
                    _ = reader.ReadString();
                    break;
            }
        }

        private void LookAtKey(ref WireReader reader)
        {
            bool isSigned = reader.ReadBoolean();
            _ = reader.ReadString();
            ReadOnlySpan<byte> blob = reader.ReadString();
            string key = Convert.ToHexString(blob);
            if (_acceptedKeys.Contains(key))
            {
                throw new InvalidOperationException("The client offers a key that the server has accepted.");
            }

            if (isSigned)
            {
                _signedKey = key;
                _ = reader.ReadString();
                var answer = new WireReader(_answer.Span, "the server's answer");
                bool isTaken = answer.ReadByte() == SshMessage.UserAuthReply60;
                _ = answer.ReadString();
                if (!isTaken || !answer.ReadString().SequenceEqual(blob))
                {
                    throw new InvalidOperationException("The client signs for a key that the server has not said it would take.");
                }
            }
        }

        // The number of prompts in a USERAUTH_INFO_REQUEST, which stands behind three strings.
        private static uint PromptsOf(ReadOnlySpan<byte> request)
        {
            var reader = new WireReader(request, "the server's answer");
            _ = reader.ReadByte();
            _ = reader.ReadString();
            _ = reader.ReadString();
            _ = reader.ReadString();
            return reader.ReadUInt32();
        }
    }

    // The layer behind the login, which nothing comes to but what the server says behind the success.
    private sealed class NextLayer : ISshPacketHandler
    {
        public bool OnPacket(ReadOnlySpan<byte> payload) => true;

        public int TakePacket(Span<byte> destination) => 0;

        public void OnClosed(RemoteException? cause) { }
    }

    // Runs each task on the thread that starts it, before it returns.
    private sealed class InlineScheduler : TaskScheduler
    {
        protected override void QueueTask(Task task) => TryExecuteTask(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => TryExecuteTask(task);

        protected override IEnumerable<Task> GetScheduledTasks() => [];
    }
}
