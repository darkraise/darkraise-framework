using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Remote;

// Reads the data types of RFC 4251 section 5 from a message, a key blob or a key file. It reads nothing past the end, and
// every failure is a RemoteProtocolException that starts with `what`: a noun phrase for the thing that is read, such as
// "KEXINIT" or "the key file". The spans it returns are parts of the data it was given.
[Experimental("DRREMOTE001")]
internal ref struct WireReader
{
    private const int MaxNameLength = 64;

    private readonly ReadOnlySpan<byte> _data;
    private readonly string _what;
    private readonly RemoteEndpoint? _endpoint;
    private int _position;

    public WireReader(ReadOnlySpan<byte> data, string what, RemoteEndpoint? endpoint = null)
    {
        ArgumentNullException.ThrowIfNull(what);
        _data = data;
        _what = what;
        _endpoint = endpoint;
    }

    public readonly int Remaining => _data.Length - _position;

    public readonly bool End => _position == _data.Length;

    // A message ends where its fields end.
    public readonly void ExpectEnd()
    {
        if (!End)
        {
            throw Malformed(string.Create(CultureInfo.InvariantCulture, $"{Remaining} bytes follow its last field"));
        }
    }

    public byte ReadByte() => ReadBytes(1)[0];

    // Any byte but 0 is true.
    public bool ReadBoolean() => ReadByte() != 0;

    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(ReadBytes(sizeof(uint)));

    public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64BigEndian(ReadBytes(sizeof(ulong)));

    // A negative count, as a peer's number cast to an int can be, is past the end as well.
    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        if ((uint)count > (uint)Remaining)
        {
            throw Malformed("it ends inside a field");
        }

        ReadOnlySpan<byte> bytes = _data.Slice(_position, count);
        _position += count;
        return bytes;
    }

    public ReadOnlySpan<byte> ReadString() => ReadBytes((int)Math.Min(ReadUInt32(), int.MaxValue));

    // A string as UTF-8, invalid bytes replaced. It is the peer's text: escape it before it is shown or logged.
    public string ReadText() => Encoding.UTF8.GetString(ReadString());

    // Leaves out a name that is not 1 to 64 printable US-ASCII characters (RFC 4251 section 6), so no list carries an
    // escape anywhere. The order and the repeats are the peer's. A list longer than maxLength has passed the limit whether or
    // not all of it is there.
    public string[] ReadNameList(int maxLength)
    {
        uint length = ReadUInt32();
        if (length > maxLength)
        {
            throw RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxNameListLength), maxLength, _endpoint);
        }

        ReadOnlySpan<byte> list = ReadBytes((int)length);
        var names = new List<string>();
        foreach (Range range in list.Split((byte)','))
        {
            ReadOnlySpan<byte> name = list[range];
            if (name.Length is >= 1 and <= MaxNameLength && name.IndexOfAnyExceptInRange((byte)0x21, (byte)0x7E) < 0)
            {
                names.Add(Encoding.ASCII.GetString(name));
            }
        }

        return [.. names];
    }

    // An mpint that is not negative, big-endian without its leading zeros: empty for 0. Strict also refuses a zero byte
    // that the value does not need, which RFC 4251 section 5 forbids, so that every value has one encoding.
    public ReadOnlySpan<byte> ReadUnsignedMpint(bool strict = false)
    {
        ReadOnlySpan<byte> value = ReadString();
        if (value.IsEmpty)
        {
            return value;
        }

        if (value[0] >= 0x80)
        {
            throw Malformed("it holds a negative number");
        }

        if (strict && value[0] == 0 && (value.Length == 1 || value[1] < 0x80))
        {
            throw Malformed("it holds a number with a needless zero byte");
        }

        int first = value.IndexOfAnyExcept((byte)0);
        return first < 0 ? [] : value[first..];
    }

    private readonly RemoteProtocolException Malformed(string fault) => new($"{_what} is malformed: {fault}.", _endpoint);
}
