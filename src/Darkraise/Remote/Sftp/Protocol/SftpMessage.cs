using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Darkraise.Remote.Sftp.Protocol;

// A message to the server in one rented buffer: uint32 length, byte type, uint32 id, body. Each writer appends to the body and
// returns the message. Seal comes last and fills in length and id, for the ids are given out as the messages leave. Whoever
// holds the message gives its buffer back with Release, however it ends; from then on it takes nothing more. An array goes back
// cleared, for it held paths or the bytes of a file. One thread at a time.
[Experimental("DRREMOTE001")]
internal sealed class SftpMessage
{
    // The length field counts what follows it.
    public const int HeaderSize = sizeof(uint) + sizeof(byte) + sizeof(uint);

    // The flags of ATTRS (draft-ietf-secsh-filexfer-02 section 5), in the order in which their fields follow.
    public const uint LengthFlag = 0x0000_0001;
    public const uint OwnerFlag = 0x0000_0002;
    public const uint PermissionsFlag = 0x0000_0004;
    public const uint TimesFlag = 0x0000_0008;
    public const uint ExtendedFlag = 0x8000_0000;

    // The type of a file stands above its permissions, as in st_mode: 0170000 in octal, and in it 0100000 a file, 0040000 a
    // directory and 0120000 a link.
    public const uint TypeBits = 0xF000;
    public const uint FileBits = 0x8000;
    public const uint DirectoryBits = 0x4000;
    public const uint SymbolicLinkBits = 0xA000;

    private const int TypeOffset = sizeof(uint);
    private const int IdOffset = TypeOffset + sizeof(byte);
    private const int Nothing = -1;

    private byte[]? _buffer;

    // What Reserve has given out and Commit has not taken yet.
    private int _reserved = Nothing;

    public SftpMessage(SftpMessageType type, int room = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(room);
        _buffer = RemoteBuffers.Rent(checked(HeaderSize + room));
        _buffer[TypeOffset] = (byte)type;
    }

    // The whole message, as SftpHello.MaxRequestLength counts it.
    public int Length { get; private set; } = HeaderSize;

    public SftpMessage UInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(Append(sizeof(uint)), value);
        return this;
    }

    public SftpMessage UInt64(ulong value)
    {
        BinaryPrimitives.WriteUInt64BigEndian(Append(sizeof(ulong)), value);
        return this;
    }

    // A string: its length, then its bytes.
    public SftpMessage Bytes(ReadOnlySpan<byte> value)
    {
        Span<byte> target = Append(checked(sizeof(uint) + value.Length));
        BinaryPrimitives.WriteUInt32BigEndian(target, (uint)value.Length);
        value.CopyTo(target[sizeof(uint)..]);
        return this;
    }

    // As Path, but it may be empty: the name of an extension, or of a user.
    public SftpMessage Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Bytes(value.Length == 0 ? [] : SftpText.Encode(value, nameof(value)));
    }

    // A path or the target of a link. What cannot be one is an ArgumentException for the parameter that the caller passes on.
    public SftpMessage Path(string path, [CallerArgumentExpression(nameof(path))] string? parameter = null) =>
        Bytes(SftpText.Encode(path, parameter ?? nameof(path)));

    // ATTRS with the members that are not null, and with none at all without an argument. The owner's two numbers share a flag,
    // and so do the two times, so half of a pair cannot be sent. Times are whole seconds since 1970 in 32 bits.
    public SftpMessage Attributes(SftpAttributes? attributes = null)
    {
        if (attributes is null)
        {
            return UInt32(0);
        }

        if (attributes.UserId.HasValue != attributes.GroupId.HasValue)
        {
            throw new ArgumentException("The numbers of the user and the group are set together.", nameof(attributes));
        }

        if (attributes.LastAccessTime.HasValue != attributes.LastWriteTime.HasValue)
        {
            throw new ArgumentException("The times of the last access and the last write are set together.", nameof(attributes));
        }

        UInt32(
            (attributes.Length is null ? 0 : LengthFlag)
                | (attributes.UserId is null ? 0 : OwnerFlag)
                | (attributes.Permissions is null ? 0 : PermissionsFlag)
                | (attributes.LastWriteTime is null ? 0 : TimesFlag)
        );
        if (attributes.Length is { } length)
        {
            UInt64((ulong)length);
        }

        if (attributes.UserId is { } user && attributes.GroupId is { } group)
        {
            UInt32(user).UInt32(group);
        }

        if (attributes.Permissions is { } permissions)
        {
            UInt32((uint)permissions | BitsOf(attributes.Type));
        }

        if (attributes.LastAccessTime is { } access && attributes.LastWriteTime is { } write)
        {
            UInt32(SecondsOf(access)).UInt32(SecondsOf(write));
        }

        return this;
    }

    // Room for a string that comes last, to be filled in place: a WRITE's data is read from the disk straight behind its
    // header. Commit says how much of it was filled.
    public Memory<byte> Reserve(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        byte[] buffer = RoomFor(checked(sizeof(uint) + count));
        _reserved = count;
        return buffer.AsMemory(Length + sizeof(uint), count);
    }

    // What lies behind the filled bytes is left from an earlier use of the buffer, so no more than was reserved goes out.
    public void Commit(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _reserved);
        _reserved = Nothing;
        BinaryPrimitives.WriteUInt32BigEndian(Append(sizeof(uint)), (uint)count);
        Length += count;
    }

    // The whole message, ready to be sent. In an INIT the version stands where others have their id.
    public ReadOnlyMemory<byte> Seal(uint id)
    {
        byte[] buffer = RoomFor(0);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)(Length - sizeof(uint)));
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(IdOffset), id);
        return buffer.AsMemory(0, Length);
    }

    // Once, however often it is called: a buffer that went back twice would be handed to two owners.
    public void Release()
    {
        byte[]? buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
        {
            RemoteBuffers.Return(buffer, clear: true);
        }
    }

    private static uint BitsOf(SftpFileType type) =>
        type switch
        {
            SftpFileType.File => FileBits,
            SftpFileType.Directory => DirectoryBits,
            SftpFileType.SymbolicLink => SymbolicLinkBits,
            _ => 0,
        };

    private static uint SecondsOf(DateTimeOffset time) => (uint)Math.Clamp(time.ToUnixTimeSeconds(), 0, uint.MaxValue);

    private Span<byte> Append(int count)
    {
        Span<byte> target = RoomFor(count).AsSpan(Length, count);
        Length += count;
        return target;
    }

    // The buffer, with room for `count` bytes behind what is written.
    private byte[] RoomFor(int count)
    {
        byte[] buffer = _buffer ?? throw new ObjectDisposedException(nameof(SftpMessage));
        if (_reserved != Nothing)
        {
            throw new InvalidOperationException("Room is reserved in the message, and nothing goes behind it before Commit.");
        }

        int end = checked(Length + count);
        if (end <= buffer.Length)
        {
            return buffer;
        }

        byte[] larger = RemoteBuffers.Rent((int)Math.Min(Math.Max(2L * buffer.Length, end), Array.MaxLength));
        buffer.AsSpan(0, Length).CopyTo(larger);
        _buffer = larger;
        RemoteBuffers.Return(buffer, clear: true);
        return larger;
    }
}
