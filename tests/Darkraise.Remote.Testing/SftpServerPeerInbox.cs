using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// Cuts what the client sends into its messages. The caller guards it.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerInbox(SftpServerPeerProgram program)
{
    // The most that the length field of a message may say, which does not count itself.
    public const int MaxLength = 262_144;

    // The type and the id, which every message has.
    private const int MinLength = SftpPeerMessages.HeaderLength - sizeof(uint);

    private readonly byte[] _header = new byte[SftpPeerMessages.HeaderLength];

    // How much of the message that is coming in is there, of its header and of its body.
    private int _headerCount;
    private int _bodyCount;

    // The body, whose buffer may be longer. Those of a WRITE come from the pool.
    private byte[] _body = [];
    private int _bodyLength;

    // Set for a length that no message has. sftp-server cannot go on behind it, and nothing is read any more.
    public string? Breach { get; private set; }

    // Takes in bytes up to the end of a message, and returns that. Null: all are taken in, and the message goes on.
    public SftpPeerRequest? Take(ref ReadOnlySpan<byte> bytes)
    {
        if (Breach is not null)
        {
            return null;
        }

        if (_headerCount < _header.Length)
        {
            Copy(ref bytes, _header, ref _headerCount);
            if (!TryBegin())
            {
                return null;
            }
        }

        Copy(ref bytes, _body.AsSpan(0, _bodyLength), ref _bodyCount);
        if (_bodyCount < _bodyLength)
        {
            return null;
        }

        var type = (SftpMessageType)_header[sizeof(uint)];
        byte[] body = _body;
        _body = [];
        _headerCount = 0;
        return new SftpPeerRequest(
            program,
            type,
            BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(sizeof(uint) + 1)),
            body.AsMemory(0, _bodyLength),
            type == SftpMessageType.Write ? body : null
        );
    }

    private static void Copy(ref ReadOnlySpan<byte> bytes, Span<byte> into, ref int count)
    {
        int part = Math.Min(bytes.Length, into.Length - count);
        bytes[..part].CopyTo(into[count..]);
        bytes = bytes[part..];
        count += part;
    }

    // Makes room for the body once the header is there.
    private bool TryBegin()
    {
        if (_headerCount < sizeof(uint))
        {
            return false;
        }

        uint length = BinaryPrimitives.ReadUInt32BigEndian(_header);
        if (length is < MinLength or > MaxLength)
        {
            Breach = string.Create(CultureInfo.InvariantCulture, $"No message has a length of {length}.");
            return false;
        }

        if (_headerCount < _header.Length)
        {
            return false;
        }

        _bodyCount = 0;
        _bodyLength = (int)length - MinLength;
        _body =
            _header[sizeof(uint)] == (byte)SftpMessageType.Write
                ? ArrayPool<byte>.Shared.Rent(_bodyLength)
                : new byte[_bodyLength];
        return true;
    }
}
