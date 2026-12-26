using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Sftp.Protocol;

// Reads the bodies of a server's answers: what stands behind length, type and id. Nothing here keeps a span, or sizes
// anything by a number of the server that the body has not borne out. A body that ends early, or counts more than it can hold,
// is a RemoteProtocolException, which ends the client. What stands behind the last field is passed over, as in OpenSSH.
[Experimental("DRREMOTE001")]
internal static class SftpAnswers
{
    public const uint ProtocolVersion = 3;

    // The draft's section 6: a handle has no more bytes than this.
    public const int MaxHandleLength = 256;

    // In bytes. File systems in use stop at 255 bytes, or at 255 characters that have up to three bytes each.
    public const int MaxNameLength = 1_024;
    public const int MaxLongNameLength = 1_024;

    // The data of a READ or a WRITE when the server does not say how much it takes (the draft's section 3), and the least that
    // is asked for whatever it says.
    private const int DefaultDataLength = 32 * 1024;
    private const int SmallestDataLength = 512;

    // The room that a message keeps beside the data of a READ or a WRITE: OpenSSH's number.
    private const int DataOverhead = 1_024;

    // What a WRITE has beside its data at the most: a handle, an offset and the length of the data.
    private const int WriteOverhead = SftpMessage.HeaderSize + sizeof(uint) + MaxHandleLength + sizeof(ulong) + sizeof(uint);

    // The fewest bytes of an entry in a NAME, which are two empty strings and the flags of its ATTRS, and of a pair in ATTRS.
    private const int SmallestEntryLength = 3 * sizeof(uint);
    private const int SmallestPairLength = 2 * sizeof(uint);

    // Of the drafts after version 3, and some servers send it in version 3 too: a directory on the way is not there.
    private const uint NoSuchPath = 10;

    private const uint PermissionBits = 0x0FFF;
    private const ulong ReadOnlyVolume = 1;

    private const string VersionMessage = "The SFTP server's VERSION";
    private const string HandleMessage = "The SFTP server's HANDLE";
    private const string NameMessage = "The SFTP server's NAME";
    private const string AttributesMessage = "The SFTP server's ATTRS";
    private const string StatusMessage = "The SFTP server's STATUS";

    // The answer to INIT. `body` is what follows the version, which stands where others have their id. An extension counts in
    // the version this module knows, and a server may announce one in several.
    public static SftpHello Version(uint version, ReadOnlySpan<byte> body, RemoteLimits limits, RemoteEndpoint? endpoint = null)
    {
        if (version != ProtocolVersion)
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"The server speaks version {version} of SFTP, and this side speaks version {ProtocolVersion} alone."
            );
            throw new RemoteProtocolException(message, endpoint);
        }

        var reader = new WireReader(body, VersionMessage, endpoint);
        SftpExtensions extensions = SftpExtensions.None;
        while (!reader.End)
        {
            extensions |= (reader.ReadText(), reader.ReadText()) switch
            {
                ("posix-rename@openssh.com", "1") => SftpExtensions.PosixRename,
                ("statvfs@openssh.com", "2") => SftpExtensions.StatVfs,
                ("fstatvfs@openssh.com", "2") => SftpExtensions.FStatVfs,
                ("hardlink@openssh.com", "1") => SftpExtensions.HardLink,
                ("fsync@openssh.com", "1") => SftpExtensions.FSync,
                ("lsetstat@openssh.com", "1") => SftpExtensions.LSetStat,
                ("limits@openssh.com", "1") => SftpExtensions.Limits,
                ("expand-path@openssh.com", "1") => SftpExtensions.ExpandPath,
                ("copy-data", "1") => SftpExtensions.CopyData,
                ("home-directory", "1") => SftpExtensions.HomeDirectory,
                ("users-groups-by-id@openssh.com", "1") => SftpExtensions.UsersGroupsById,
                _ => SftpExtensions.None,
            };
        }

        return Settle(extensions, request: 0, read: 0, write: 0, limits);
    }

    // The answer to limits@openssh.com, put into what VERSION gave. The number of handles at its end is not kept: a server may
    // count files of its own in it, so it promises nothing.
    public static SftpHello Limits(ReadOnlySpan<byte> body, SftpHello hello, RemoteLimits limits, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(body, "The SFTP server's answer about its limits", endpoint);
        ulong request = reader.ReadUInt64();
        ulong read = reader.ReadUInt64();
        ulong write = reader.ReadUInt64();
        reader.ReadUInt64();
        return Settle(hello.Extensions, request, read, write, limits);
    }

    // A HANDLE: bytes that mean something to the server alone.
    public static byte[] Handle(ReadOnlySpan<byte> body, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(body, HandleMessage, endpoint);
        ReadOnlySpan<byte> handle = reader.ReadString();
        if (handle.Length > MaxHandleLength)
        {
            string fault = string.Create(
                CultureInfo.InvariantCulture,
                $"it has {handle.Length} bytes, and {MaxHandleLength} are the most"
            );
            throw Malformed(HandleMessage, fault, endpoint);
        }

        return handle.ToArray();
    }

    // A NAME of one, which answers a question for a path. The path comes out as the server sent it, so it may be empty or hold
    // U+0000, and SftpMessage.Path does not take it then.
    public static string Name(ReadOnlySpan<byte> body, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(body, NameMessage, endpoint);
        uint count = reader.ReadUInt32();
        if (count != 1)
        {
            string fault = string.Create(CultureInfo.InvariantCulture, $"it holds {count} names and not one");
            throw Malformed(NameMessage, fault, endpoint);
        }

        ReadOnlySpan<byte> name = reader.ReadString();
        reader.ReadString();
        ReadAttributes(ref reader, NameMessage, endpoint);
        return SftpText.Decode(name);
    }

    public static SftpAttributes Attributes(ReadOnlySpan<byte> body, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(body, AttributesMessage, endpoint);
        return ReadAttributes(ref reader, AttributesMessage, endpoint);
    }

    // The NAME of a READDIR. Returns how many entries came, the dropped ones included, and none is the end of the listing. `.`
    // and `..` are left out, and so is a name that no file can have, which goes to `refused`.
    public static int Entries(
        ReadOnlySpan<byte> body,
        string directory,
        List<SftpEntry> into,
        SftpRefusedNames refused,
        RemoteEndpoint? endpoint = null
    )
    {
        var reader = new WireReader(body, NameMessage, endpoint);
        uint count = reader.ReadUInt32();
        ExpectRoom(count, reader.Remaining, SmallestEntryLength, NameMessage, endpoint);
        for (uint i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> name = reader.ReadString();
            ReadOnlySpan<byte> longName = reader.ReadString();
            SftpAttributes attributes = ReadAttributes(ref reader, NameMessage, endpoint);
            if (name.SequenceEqual("."u8) || name.SequenceEqual(".."u8))
            {
                continue;
            }

            if (name.Length is 0 or > MaxNameLength || name.ContainsAny((byte)'/', (byte)0))
            {
                refused.Add(SftpText.Decode(name));
                continue;
            }

            into.Add(new SftpEntry(directory, SftpText.Decode(name), attributes, SftpText.Decode(CutLongName(longName))));
        }

        return (int)count;
    }

    // The answer to statvfs@openssh.com and fstatvfs@openssh.com. Two of its eleven numbers are passed over: the free files with
    // those that are kept for the administrator, and the number of the file system.
    public static SftpVolume Volume(ReadOnlySpan<byte> body, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(body, "The SFTP server's answer about a volume", endpoint);
        ulong blockLength = reader.ReadUInt64();
        ulong fragmentLength = reader.ReadUInt64();
        ulong total = reader.ReadUInt64();
        ulong free = reader.ReadUInt64();
        ulong available = reader.ReadUInt64();
        ulong files = reader.ReadUInt64();
        reader.ReadUInt64();
        ulong availableFiles = reader.ReadUInt64();
        reader.ReadUInt64();
        ulong flags = reader.ReadUInt64();
        ulong nameLength = reader.ReadUInt64();

        // The three sizes count fragments, or blocks where a server sends 0 for the length of a fragment.
        ulong unit = fragmentLength == 0 ? blockLength : fragmentLength;

        // A file system that makes room for files as they come counts none, or sends -1.
        bool countsFiles = files is not (0 or ulong.MaxValue);
        return new SftpVolume
        {
            TotalBytes = Saturate(total, unit),
            FreeBytes = Saturate(free, unit),
            AvailableBytes = Saturate(available, unit),
            TotalFiles = countsFiles ? Saturate(files) : null,
            AvailableFiles = countsFiles ? Saturate(availableFiles) : null,
            MaxNameLength = Saturate(nameLength),
            IsReadOnly = (flags & ReadOnlyVolume) != 0,
        };
    }

    // The answer to users-groups-by-id@openssh.com: the names in the order of the numbers that were asked for, an empty string
    // for a number without one.
    public static (string[] Users, string[] Groups) Owners(
        ReadOnlySpan<byte> body,
        int users,
        int groups,
        RemoteEndpoint? endpoint = null
    )
    {
        var reader = new WireReader(body, "The SFTP server's answer about owners", endpoint);
        ReadOnlySpan<byte> userNames = reader.ReadString();
        ReadOnlySpan<byte> groupNames = reader.ReadString();
        return (ReadNames(userNames, users, endpoint), ReadNames(groupNames, groups, endpoint));
    }

    // The code of a STATUS: None for a success.
    public static SftpError Code(ReadOnlySpan<byte> status, RemoteEndpoint? endpoint = null)
    {
        var reader = new WireReader(status, StatusMessage, endpoint);
        return ReadCode(ref reader);
    }

    // The exception for a STATUS that is no success. `operation` ends the words "The server refused to", and the path follows it
    // in quotation marks. A server may leave out its message. The language tag behind that is not read: some leave it out too.
    public static SftpException Refusal(
        ReadOnlySpan<byte> status,
        string operation,
        string? path,
        RemoteEndpoint? endpoint = null
    )
    {
        var reader = new WireReader(status, StatusMessage, endpoint);
        SftpError code = ReadCode(ref reader);
        string said = reader.End ? "" : RemoteText.EscapeShort(reader.ReadString());
        string reason = Describe(code);
        string where = path is null ? "" : $" \"{RemoteText.EscapeShort(path)}\"";
        string more = IsStandard(said, code, reason) ? "" : $" It says: \"{said}\".";
        return new SftpException($"The server refused to {operation}{where}: {reason}.{more}", code, path, endpoint, said);
    }

    // 0 stands for a number that the server did not give.
    private static SftpHello Settle(SftpExtensions extensions, ulong request, ulong read, ulong write, RemoteLimits limits)
    {
        const int Smallest = RemoteLimits.SmallestSftpMessageLength;
        int most = limits.MaxSftpMessageLength;
        int maxRequest = Keep(request, Smallest, Smallest, most);
        int maxRead = Keep(read, DefaultDataLength, SmallestDataLength, most - DataOverhead);
        int maxWrite = Keep(write, DefaultDataLength, SmallestDataLength, most - DataOverhead);
        return new SftpHello(extensions, maxRead, Math.Min(maxWrite, maxRequest - WriteOverhead), maxRequest);
    }

    private static int Keep(ulong value, int standard, int smallest, int largest) =>
        (int)Math.Clamp(value == 0 ? (ulong)standard : value, (ulong)smallest, (ulong)largest);

    private static SftpAttributes ReadAttributes(ref WireReader reader, string what, RemoteEndpoint? endpoint)
    {
        uint flags = reader.ReadUInt32();
        long? length = null;
        if ((flags & SftpMessage.LengthFlag) != 0)
        {
            ulong value = reader.ReadUInt64();
            length = value <= long.MaxValue ? (long)value : null;
        }

        uint? user = null;
        uint? group = null;
        if ((flags & SftpMessage.OwnerFlag) != 0)
        {
            user = reader.ReadUInt32();
            group = reader.ReadUInt32();
        }

        SftpFileType type = SftpFileType.Unknown;
        UnixFileMode? permissions = null;
        if ((flags & SftpMessage.PermissionsFlag) != 0)
        {
            uint mode = reader.ReadUInt32();
            type = TypeOf(mode);
            permissions = (UnixFileMode)(mode & PermissionBits);
        }

        DateTimeOffset? access = null;
        DateTimeOffset? write = null;
        if ((flags & SftpMessage.TimesFlag) != 0)
        {
            access = DateTimeOffset.FromUnixTimeSeconds(reader.ReadUInt32());
            write = DateTimeOffset.FromUnixTimeSeconds(reader.ReadUInt32());
        }

        if ((flags & SftpMessage.ExtendedFlag) != 0)
        {
            uint pairs = reader.ReadUInt32();
            ExpectRoom(pairs, reader.Remaining, SmallestPairLength, what, endpoint);
            for (uint i = 0; i < pairs; i++)
            {
                reader.ReadString();
                reader.ReadString();
            }
        }

        return new SftpAttributes
        {
            Type = type,
            Length = length,
            UserId = user,
            GroupId = group,
            Permissions = permissions,
            LastAccessTime = access,
            LastWriteTime = write,
        };
    }

    private static SftpFileType TypeOf(uint mode) =>
        (mode & SftpMessage.TypeBits) switch
        {
            SftpMessage.FileBits => SftpFileType.File,
            SftpMessage.DirectoryBits => SftpFileType.Directory,
            SftpMessage.SymbolicLinkBits => SftpFileType.SymbolicLink,
            _ => SftpFileType.Other,
        };

    // A count is held against the bytes that are left before anything is done for it.
    private static void ExpectRoom(uint count, int remaining, int smallest, string what, RemoteEndpoint? endpoint)
    {
        if (count > remaining / smallest)
        {
            string fault = string.Create(CultureInfo.InvariantCulture, $"it counts {count} items in {remaining} bytes");
            throw Malformed(what, fault, endpoint);
        }
    }

    // As many names as there were numbers: with one missing, everything behind it would name somebody else.
    private static string[] ReadNames(ReadOnlySpan<byte> list, int count, RemoteEndpoint? endpoint)
    {
        var reader = new WireReader(list, "The SFTP server's list of owners", endpoint);
        string[] names = new string[count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = SftpText.Decode(reader.ReadString());
        }

        reader.ExpectEnd();
        return names;
    }

    // Never inside a character, whose rest would come out as bytes that are none.
    private static ReadOnlySpan<byte> CutLongName(ReadOnlySpan<byte> longName)
    {
        if (longName.Length <= MaxLongNameLength)
        {
            return longName;
        }

        int end = MaxLongNameLength;
        while (end > MaxLongNameLength - 3 && (longName[end] & 0xC0) == 0x80)
        {
            end--;
        }

        return longName[..end];
    }

    private static long Saturate(ulong value) => (long)Math.Min(value, long.MaxValue);

    private static long Saturate(ulong count, ulong unit) =>
        Math.BigMul(count, unit, out ulong low) == 0 ? Saturate(low) : long.MaxValue;

    // A code is 32 bits without a sign, and the enumeration keeps one it has no name for, but for the one that has the meaning of
    // another.
    private static SftpError ReadCode(ref WireReader reader)
    {
        uint code = reader.ReadUInt32();
        return code == NoSuchPath ? SftpError.NoSuchFile : (SftpError)unchecked((int)code);
    }

    private static string Describe(SftpError code) =>
        code switch
        {
            SftpError.EndOfFile => "end of file",
            SftpError.NoSuchFile => "no such file",
            SftpError.PermissionDenied => "permission denied",
            SftpError.Failure => "failure",
            SftpError.BadMessage => "bad message",
            SftpError.NoConnection => "no connection",
            SftpError.ConnectionLost => "connection lost",
            SftpError.OperationUnsupported => "operation unsupported",
            SftpError.FileAlreadyExists => "file already exists",
            _ => string.Create(CultureInfo.InvariantCulture, $"code {unchecked((uint)code)}"),
        };

    // Whether the server's own words say no more than its code: the protocol's words for it, or those of a Unix system for a
    // file that is not there.
    private static bool IsStandard(string said, SftpError code, string reason)
    {
        string words = said.TrimEnd('.');
        return words.Length == 0
            || words.Equals(reason, StringComparison.OrdinalIgnoreCase)
            || (code == SftpError.NoSuchFile && words.Equals("no such file or directory", StringComparison.OrdinalIgnoreCase));
    }

    private static RemoteProtocolException Malformed(string what, string fault, RemoteEndpoint? endpoint) =>
        new($"{what} is malformed: {fault}.", endpoint);
}
