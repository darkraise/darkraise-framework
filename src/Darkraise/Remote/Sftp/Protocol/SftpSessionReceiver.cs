using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Sftp.Protocol;

// Puts the server's messages together from pieces of any size and hands each answer to its call. It belongs to the receive loop,
// so it takes no lock, and whatever it throws ends the session. A byte is copied once, into the buffer that its caller gets,
// and one that nobody wants is not copied at all.
//
// The numbers that size a buffer are checked before it is rented: the length of the message against the limit, and that of a
// DATA's bytes against what was asked for.
[Experimental("DRREMOTE001")]
internal sealed class SftpSessionReceiver(SftpSession session, bool isGreeted)
{
    // Where a message has its type, and its id or, in INIT and VERSION, its version.
    public const int TypeOffset = sizeof(uint);
    public const int IdOffset = TypeOffset + sizeof(byte);

    private const int LengthSize = sizeof(uint);
    private const int HeaderSize = SftpMessage.HeaderSize;

    // A DATA has the length of its bytes behind the header.
    private const int DataHeaderSize = HeaderSize + sizeof(uint);

    // What the length of a message counts at least: the type and the id.
    private const int SmallestLength = HeaderSize - LengthSize;

    // How much is shown of something that is no SFTP.
    private const int MaxShownBytes = 64;

    private readonly byte[] _header = new byte[DataHeaderSize];

    // How much of the header is there, and how much is needed for the next step. The length is looked at before the rest: when
    // the server's words are no SFTP, there may be nothing more to wait for.
    private int _headerLength;
    private int _headerNeeded = LengthSize;

    // Before VERSION nothing else may come, and from then on every message is the answer to a request.
    private bool _isGreeted = isGreeted;

    // The message whose header is there: its type, the call it answers, which VERSION has none of, and how many bytes of it are
    // still to come.
    private SftpMessageType _type;
    private SftpCall? _call;
    private int _rest;

    // Its body: the buffer, which is null when nobody wants it, how much belongs into it, and how much is there. What follows
    // behind that is passed over.
    private bool _isInBody;
    private byte[]? _body;
    private int _bodyLength;
    private int _bodyRead;

    // Takes the next bytes, up to where the session has ended.
    public void Take(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty && !session.HasEnded)
        {
            data = _isInBody ? TakeBody(data) : TakeHeader(data);
        }
    }

    private ReadOnlySpan<byte> TakeHeader(ReadOnlySpan<byte> data)
    {
        int count = Math.Min(data.Length, _headerNeeded - _headerLength);
        data[..count].CopyTo(_header.AsSpan(_headerLength));
        _headerLength += count;
        data = data[count..];
        if (_headerLength == _headerNeeded)
        {
            switch (_headerNeeded)
            {
                case LengthSize:
                    ReadLength(data);
                    break;
                case HeaderSize:
                    ReadTypeAndId(data);
                    break;
                default:
                    ReadDataLength();
                    break;
            }
        }

        return data;
    }

    // `behind` is what came with these bytes, to be shown when they are no SFTP.
    private void ReadLength(ReadOnlySpan<byte> behind)
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(_header);
        int limit = session.Settings.Limits.MaxSftpMessageLength;
        if (length >= SmallestLength && length <= limit)
        {
            _rest = (int)length - SmallestLength;
            _headerNeeded = HeaderSize;
            return;
        }

        if (!_isGreeted)
        {
            throw NotSftp(behind);
        }

        if (length > limit)
        {
            throw RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxSftpMessageLength), limit, session.Settings.Endpoint);
        }

        throw Malformed(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server sent an SFTP message of {length} bytes, which has no room for its type and its id."
            )
        );
    }

    private void ReadTypeAndId(ReadOnlySpan<byte> behind)
    {
        _type = (SftpMessageType)_header[TypeOffset];
        SftpLog.Received(session.Settings, _header);
        if (!_isGreeted)
        {
            if (_type != SftpMessageType.Version)
            {
                throw NotSftp(behind);
            }

            BeginBody(_rest, isWanted: true);
            return;
        }

        uint id = BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(IdOffset));
        _call = session.FindCall(id);
        if (_call is null)
        {
            throw Malformed(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent the SFTP message {_type} for the id {id}, which no open request has."
                )
            );
        }

        if (_type != _call.AnswerType && _type != SftpMessageType.Status)
        {
            throw Malformed($"The server answered {_call.RequestType} with {_type}, where {_call.AnswerType} was due.");
        }

        if (_type != SftpMessageType.Data)
        {
            BeginBody(_rest, _call.Wants(_type));
        }
        else if (_rest >= sizeof(uint))
        {
            _headerNeeded = DataHeaderSize;
        }
        else
        {
            throw EndsEarly();
        }
    }

    private void ReadDataLength()
    {
        uint length = BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(HeaderSize));
        _rest -= sizeof(uint);
        if (length > _rest)
        {
            throw EndsEarly();
        }

        if (length > _call!.MaxData)
        {
            throw Malformed(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent {length} bytes of a file where {_call.MaxData} were asked for."
                )
            );
        }

        BeginBody((int)length, _call.Wants(_type));
    }

    private void BeginBody(int length, bool isWanted)
    {
        _isInBody = true;
        _bodyLength = isWanted ? length : 0;
        _bodyRead = 0;
        if (isWanted)
        {
            _body = length == 0 ? [] : RemoteBuffers.Rent(length);
        }

        if (_rest == 0)
        {
            EndMessage();
        }
    }

    private ReadOnlySpan<byte> TakeBody(ReadOnlySpan<byte> data)
    {
        int count = Math.Min(data.Length, _rest);
        int wanted = Math.Min(count, _bodyLength - _bodyRead);
        data[..wanted].CopyTo(_body.AsSpan(_bodyRead));
        _bodyRead += wanted;
        _rest -= count;
        if (_rest == 0)
        {
            EndMessage();
        }

        return data[count..];
    }

    // The next message begins here, whatever becomes of this one.
    private void EndMessage()
    {
        SftpCall? call = _call;
        byte[]? body = _body;
        _call = null;
        _body = null;
        _isInBody = false;
        _headerLength = 0;
        _headerNeeded = LengthSize;
        if (call is null)
        {
            _isGreeted = true;
            uint version = BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(IdOffset));
            session.OnVersion(version, body.AsSpan(0, _bodyLength));
            if (_bodyLength > 0)
            {
                RemoteBuffers.Return(body!);
            }

            return;
        }

        if (_type == SftpMessageType.Status && body is not null)
        {
            CheckStatus(call, body.AsSpan(0, _bodyLength));
        }

        session.OnAnswer(call, _type, body, _bodyLength);
    }

    // So that no caller has to: a STATUS that he gets can be read, and is no success where something had to come. It may end
    // behind its code, and behind the message that follows.
    private void CheckStatus(SftpCall call, ReadOnlySpan<byte> status)
    {
        var reader = new WireReader(status, "The SFTP server's STATUS", session.Settings.Endpoint);
        uint code = reader.ReadUInt32();
        if (!reader.End)
        {
            reader.ReadString();
        }

        if (code == (uint)SftpError.None && call.AnswerType != SftpMessageType.Status)
        {
            throw Malformed($"The server answered {call.RequestType} with a success, where {call.AnswerType} was due.");
        }
    }

    // Nearly always it is what a login script of the user prints, and the words tell which one.
    private RemoteProtocolException NotSftp(ReadOnlySpan<byte> behind)
    {
        int more = Math.Min(behind.Length, MaxShownBytes - _headerLength);
        byte[] shown = [.. _header.AsSpan(0, _headerLength), .. behind[..more]];
        return Malformed(
            $"The server did not answer with SFTP but with \"{RemoteText.EscapeShort(shown)}\". The usual cause is a login script of"
                + " the user that prints something. It must print nothing when no terminal is there."
        );
    }

    private RemoteProtocolException EndsEarly() => Malformed($"The server's {_type} for {_call!.RequestType} ends early.");

    private RemoteProtocolException Malformed(string message) => new(message, session.Settings.Endpoint);
}
