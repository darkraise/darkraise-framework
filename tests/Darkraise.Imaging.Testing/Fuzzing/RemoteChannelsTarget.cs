using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>remote-ssh-channels-messages</c> target: a selector byte, then what happens on a connection with four channels, which
/// have been asked for when it begins. Each step starts with two bytes. When they are not zero they are the length of a
/// message of the server (RFC 4254), which follows. When they are zero, one more byte says what the client does:
/// <c>byte % 4</c> names the channel, and <c>byte / 4 % 8</c> is 0 to write, 1 to end the data, 2 to close, 3 and 4 for a request
/// with and without a reply, 5 and 6 to stop reading the data and the error output, and 7 for a global request, and for a new
/// channel where that one is closed.
/// </summary>
/// <remarks>
/// The bits of the selector: 1 is a server that confirms each channel by itself, 2 a client that reads now and then instead
/// of all the time, 4 a clock that moves, under which no window grows, and 8 a link that takes packets now and then. These
/// are findings too: a byte that is lost, comes twice or reaches the wrong reader; a packet for a channel that this side has
/// closed, or data behind its EOF; more channels than the limit allows; and a call that still waits when the connection has
/// ended.
/// </remarks>
public static class RemoteChannelsTarget
{
    /// <summary>The largest input run: a step takes three bytes at least, so this is many of them.</summary>
    public const int MaxInputBytes = 65_536;

    // The segments in which a channel keeps what nobody has read yet.
    private const long MaxRequest = 32_768;

    // Such a segment goes back when it was read empty, and the next byte rents another one. Where the client reads in every
    // eighth step only, 68 bytes of input can rent three of them, which makes 95 MB.
    private const long BufferBudget = 134_217_728;

    // Three bytes of input make a request and a channel that the limit refuses: messages, tasks, an exception, and here the
    // readers of the channel. That is about 2 KB for each of 21,845 steps.
    private const long HeapCeiling = 67_108_864;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "remote-ssh-channels-messages",
            [RemoteRun.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/RemoteChannelsTarget.cs",
                "src/Darkraise/Remote/IRemoteByteSink.cs",
                "src/Darkraise/Remote/RemoteConnectionException.cs",
                "src/Darkraise/Remote/RemoteDiagnostics.cs",
                "src/Darkraise/Remote/TerminalExit.cs",
                "src/Darkraise/Remote/Ssh/Channels",
                "src/Darkraise/Remote/Ssh/Transport/SshMessage.cs",
                .. RemoteRun.SharedSources,
            ],
            RemoteRun.Budgets(MaxRequest) with
            {
                BufferBudget = BufferBudget,
                HeapCeiling = HeapCeiling,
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
            var scene = new Scene(input.Span[0]);
            RemoteException? end = null;
            try
            {
                scene.Play(input.Span[1..], context.CancellationToken);
            }
            catch (RemoteProtocolException e)
            {
                // The link closes the connection for it, and everybody who waits has to hear of that.
                end = e;
            }

            scene.End(end);
        });
    }

    private static void Promise(bool holds, string broken)
    {
        if (!holds)
        {
            throw new InvalidOperationException(broken);
        }
    }

    // The link, whose two loops are this one thread, the server that says what the input says, and the client's channels.
    private sealed class Scene : ISshPacketLink
    {
        private const int LongestPayload = 32_777;

        // The server's numbers of the channels it confirms by itself: a different one each time, and none that is ever used
        // again.
        private const uint FirstPeerId = 1_000;

        private static readonly SshErrorOutput[] Outputs =
        [
            SshErrorOutput.Separate,
            SshErrorOutput.Merge,
            SshErrorOutput.Discard,
            SshErrorOutput.Separate,
        ];

        private readonly bool _confirms;
        private readonly bool _lags;
        private readonly bool _holds;
        private readonly byte[] _packet = new byte[LongestPayload];
        private readonly SshChannelMultiplexer _client;
        private readonly List<User> _users = [];
        private readonly User[] _channels = new User[Outputs.Length];
        private readonly List<Task> _requests = [];

        // The channels whose CHANNEL_OPEN has not left yet, those that have a number, and the server's numbers that are over.
        private readonly Queue<User> _asked = new();
        private readonly Dictionary<uint, User> _byId = [];
        private readonly HashSet<uint> _ended = [];
        private readonly HashSet<uint> _closed = [];
        private uint _nextPeerId = FirstPeerId;

        public Scene(byte selector)
        {
            _confirms = (selector & 1) != 0;
            _lags = (selector & 2) != 0;
            Time = new Clock((selector & 4) != 0 ? 1 : 0);
            _holds = (selector & 8) != 0;
            Limits = new RemoteLimits
            {
                MaxChannels = 8,
                MaxChannelPacketLength = 8_192,
                InitialChannelWindow = 16_384,
                MaxChannelWindow = 65_536,
                MaxTotalWindow = 262_144,
                MaxPendingReplies = 64,
            };
            _client = new SshChannelMultiplexer(this);
        }

        public ReadOnlyMemory<byte> SessionId => default;

        public RemoteEndpoint Endpoint { get; } = new("fuzz.test", 22);

        public RemoteLimits Limits { get; }

        public SshAlgorithms Algorithms => SshAlgorithms.Modern;

        public ISimpleLogger? Logger => null;

        public TimeProvider Time { get; }

        public SshServerExtensions Extensions => SshServerExtensions.None;

        public int MaxPayloadLength => LongestPayload;

        public Task Closed => Task.CompletedTask;

        public void Attach(ISshPacketHandler handler) => throw new InvalidOperationException("The channels attached themselves.");

        // The packets are taken after each step anyway.
        public void RequestSend() { }

        public void Abort(RemoteException cause) => throw cause;

        public void Play(ReadOnlySpan<byte> script, CancellationToken cancellationToken)
        {
            for (int i = 0; i < _channels.Length; i++)
            {
                Open(i);
            }

            Send();
            if (!_lags)
            {
                Read();
            }

            for (int step = 1; script.Length > sizeof(ushort); step++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(script), script.Length - sizeof(ushort));
                script = script[sizeof(ushort)..];
                if (length == 0)
                {
                    Act(script[0]);
                    script = script[1..];
                }
                else
                {
                    Take(script[..length]);
                    script = script[length..];
                }

                if (!_lags || step % 8 == 0)
                {
                    Read();
                }

                // What was read is given back now, so that the server may use it with its next message.
                if (!_holds || step % 100 == 0)
                {
                    Send();
                }

                Promise(_client.Count <= Limits.MaxChannels, "There are more channels than the limit allows.");
            }

            Read();
            Send();
        }

        // Ends the connection. Nobody may wait after that, and what a channel had received before can still be read.
        public void End(RemoteException? cause)
        {
            _client.OnClosed(cause);
            Promise(_requests.TrueForAll(static request => request.IsCompleted), "A global request still waits.");
            foreach (User user in _users)
            {
                user.Finish();
            }
        }

        private void Open(int index)
        {
            Sink? sink = index == 3 ? new Sink() : null;
            Task<SshChannel> opening = _client.OpenAsync("session", default, Outputs[index], sink, CancellationToken.None);
            var user = new User(opening, Outputs[index], sink);
            _channels[index] = user;
            _users.Add(user);
            if (!opening.IsCompleted)
            {
                _asked.Enqueue(user);
            }
        }

        private void Act(byte action)
        {
            int index = action % 4;
            User user = _channels[index];
            int what = action / 4 % 8;
            if (what == 7)
            {
                _requests.Add(_client.RequestAsync("global", default, CancellationToken.None));
                if (user.IsClosed || user.Opening.IsFaulted)
                {
                    Open(index);
                }
            }
            else if (user.Channel is { } channel)
            {
                user.Act(channel, what);
            }
        }

        // A message of the server. When the client takes data it owes them to a reader.
        private void Take(ReadOnlySpan<byte> message)
        {
            if (!_client.OnPacket(message) || message[0] is not (SshMessage.ChannelData or SshMessage.ChannelExtendedData))
            {
                return;
            }

            bool isExtended = message[0] == SshMessage.ChannelExtendedData;
            uint? type = isExtended ? BinaryPrimitives.ReadUInt32BigEndian(message[5..]) : null;
            _byId[BinaryPrimitives.ReadUInt32BigEndian(message[1..])].Expect(message[(isExtended ? 13 : 9)..], type);
        }

        // Takes what the client has to send, and looks at it as a server does.
        private void Send()
        {
            int length;
            while ((length = _client.TakePacket(_packet)) > 0)
            {
                var reader = new WireReader(_packet.AsSpan(1, length - 1), "The client's message");
                byte number = _packet[0];
                switch (number)
                {
                    case SshMessage.GlobalRequest:
                    case SshMessage.RequestFailure:
                    case SshMessage.ChannelOpenFailure:
                        break;
                    case SshMessage.ChannelOpen:
                        _ = reader.ReadString();
                        Confirm(reader.ReadUInt32());
                        break;
                    default:
                        CheckOrder(number, reader.ReadUInt32());
                        break;
                }
            }
        }

        private void Confirm(uint id)
        {
            _byId[id] = _asked.Dequeue();
            if (!_confirms)
            {
                return;
            }

            Span<byte> message = stackalloc byte[17];
            message[0] = SshMessage.ChannelOpenConfirmation;
            BinaryPrimitives.WriteUInt32BigEndian(message[1..], id);
            BinaryPrimitives.WriteUInt32BigEndian(message[5..], _nextPeerId++);
            BinaryPrimitives.WriteUInt32BigEndian(message[9..], 5_000);
            BinaryPrimitives.WriteUInt32BigEndian(message[13..], 1_000);
            Take(message);
        }

        // Only a server that chooses its numbers itself can tell its channels apart: the input gives two of them the same
        // number.
        private void CheckOrder(byte number, uint peerId)
        {
            if (!_confirms)
            {
                return;
            }

            Promise(!_closed.Contains(peerId), "A packet names a channel behind its CLOSE.");
            switch (number)
            {
                case SshMessage.ChannelData:
                    Promise(!_ended.Contains(peerId), "Data comes behind an EOF.");
                    break;
                case SshMessage.ChannelEof:
                    Promise(_ended.Add(peerId), "The data has ended twice.");
                    break;
                case SshMessage.ChannelClose:
                    _closed.Add(peerId);
                    break;
                case SshMessage.ChannelWindowAdjust:
                case SshMessage.ChannelRequest:
                case SshMessage.ChannelFailure:
                    break;
                default:
                    throw new InvalidOperationException($"The client sent message {number}.");
            }
        }

        private void Read()
        {
            foreach (User user in _channels)
            {
                user.Read();
            }
        }
    }

    // One channel and those who use it.
    private sealed class User(Task<SshChannel> opening, SshErrorOutput errorOutput, Sink? sink)
    {
        private static readonly byte[] Data = new byte[700];

        private readonly Output? _output = sink is null ? new Output(errors: false) : null;
        private readonly Output? _errors = errorOutput == SshErrorOutput.Separate ? new Output(errors: true) : null;
        private readonly List<ValueTask> _sends = [];
        private readonly List<Task> _requests = [];

        public Task<SshChannel> Opening { get; } = opening;

        public SshChannel? Channel => Opening.IsCompletedSuccessfully ? Opening.Result : null;

        public bool IsClosed { get; private set; }

        public void Act(SshChannel channel, int what)
        {
            switch (what)
            {
                case 0:
                    Keep(channel.WriteAsync(Data, CancellationToken.None));
                    break;
                case 1:
                    Keep(channel.SendEofAsync(CancellationToken.None));
                    break;
                case 2:
                    Close(channel);
                    break;
                case 3:
                    _requests.Add(channel.RequestAsync("a", Data.AsMemory(0, 3), CancellationToken.None));
                    break;
                case 4:
                    Keep(channel.NotifyAsync("b", default, CancellationToken.None));
                    break;
                case 5:
                    channel.StopReading(errors: false);
                    _output?.Stop();
                    break;
                default:
                    channel.StopReading(errors: true);
                    _errors?.Stop();
                    break;
            }
        }

        // The client has taken this data for the channel.
        public void Expect(ReadOnlySpan<byte> data, uint? type)
        {
            if (IsClosed)
            {
                return;
            }

            if (type is null || (type == 1 && errorOutput == SshErrorOutput.Merge))
            {
                _output?.Expect(data);
                sink?.Expect(data);
            }
            else if (type == 1)
            {
                _errors?.Expect(data);
            }
        }

        public void Read()
        {
            if (Channel is { } channel)
            {
                _output?.Read(channel);
                _errors?.Read(channel);
            }
        }

        // The connection has ended.
        public void Finish()
        {
            Promise(Opening.IsCompleted, "An open still waits.");
            Promise(_sends.TrueForAll(static send => send.IsCompleted), "A write still waits.");
            Promise(_requests.TrueForAll(static request => request.IsCompleted), "A request still waits.");
            if (Channel is { } channel)
            {
                Promise(channel.Completion.IsCompleted, "The channel has not ended with its connection.");
                Read();
                _output?.CheckEnd();
                _errors?.CheckEnd();
                sink?.CheckEnd(IsClosed);
            }
        }

        // Nobody awaits it: when the connection has ended it is asked whether it still waits.
        private void Keep(ValueTask send) => _sends.Add(send);

        private void Close(SshChannel channel)
        {
            Promise(channel.DisposeAsync().AsTask().IsCompletedSuccessfully, "Closing a channel waits.");
            IsClosed = true;
            _output?.Stop();
            _errors?.Stop();
            sink?.Close();
        }
    }

    // The reader of one output, who knows what is to come.
    private sealed class Output(bool errors)
    {
        private readonly byte[] _buffer = new byte[100];
        private readonly List<byte> _expected = [];
        private int _read;
        private ValueTask<int> _waiting;
        private bool _isWaiting;
        private bool _isStopped;
        private bool _hasEnded;

        public void Expect(ReadOnlySpan<byte> data)
        {
            if (!_isStopped)
            {
                _expected.AddRange(data);
            }
        }

        // Nobody reads any more, and a read that waited has ended.
        public void Stop()
        {
            _isStopped = true;
            Promise(!_isWaiting || _waiting.IsCompleted, "A read waits for a reader who has left.");
        }

        public void Read(SshChannel channel)
        {
            while (!_isStopped && !_hasEnded)
            {
                if (!_isWaiting && errors)
                {
                    Wait(channel.ReadErrorAsync(_buffer, CancellationToken.None));
                }
                else if (!_isWaiting)
                {
                    Wait(channel.ReadAsync(_buffer, CancellationToken.None));
                }

                if (!_waiting.IsCompleted)
                {
                    return;
                }

                _isWaiting = false;
                int length = 0;
                try
                {
                    length = _waiting.GetAwaiter().GetResult();
                }
                catch (RemoteException)
                {
                    // The connection has ended, which every later read says again.
                }

                if (length == 0)
                {
                    _hasEnded = true;
                    return;
                }

                Promise(
                    length <= _expected.Count - _read
                        && CollectionsMarshal.AsSpan(_expected).Slice(_read, length).SequenceEqual(_buffer.AsSpan(0, length)),
                    "A reader got other bytes than were sent to it."
                );
                _read += length;
            }
        }

        // The connection has ended and everything was read.
        public void CheckEnd() =>
            Promise(_isStopped || (_hasEnded && _read == _expected.Count), "A reader has missed something.");

        private void Wait(ValueTask<int> read)
        {
            _waiting = read;
            _isWaiting = true;
        }
    }

    private sealed class Sink : IRemoteByteSink
    {
        private int _received;
        private int _expected;
        private bool _isClosed;
        private bool _hasEnded;

        public void OnData(ReadOnlySpan<byte> data)
        {
            Promise(!_isClosed && !_hasEnded, "A sink gets data behind its end.");
            _received += data.Length;
        }

        public void OnEnd(RemoteException? cause)
        {
            Promise(!_isClosed && !_hasEnded, "A sink hears of its end twice, or after its channel was closed.");
            _hasEnded = true;
        }

        public void Expect(ReadOnlySpan<byte> data)
        {
            _expected += data.Length;
            Promise(_received == _expected, "A sink has missed something.");
        }

        public void Close() => _isClosed = true;

        public void CheckEnd(bool isClosed) => Promise(isClosed || _hasEnded, "A sink has not heard of its end.");
    }

    // A clock that moves by so much with each look at it.
    private sealed class Clock(int step) : TimeProvider
    {
        private long _now;

        public override long GetTimestamp() => _now += step;
    }
}
