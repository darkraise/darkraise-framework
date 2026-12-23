using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// Whole messages of a server, with their length, for scripts and for the server itself (draft-ietf-secsh-filexfer-02).
[Experimental("DRREMOTE001")]
internal static class SftpPeerMessages
{
    // The length, the type and the id.
    public const int HeaderLength = 9;

    // What OpenSSH's server says beside each code.
    private static readonly string[] Texts =
    [
        "Success",
        "End of file",
        "No such file",
        "Permission denied",
        "Failure",
        "Bad message",
        "No connection",
        "Connection lost",
        "Operation unsupported",
    ];

    // Any message at all: the length, the type, the id (of a VERSION, the version) and what is given.
    public static byte[] Message(SftpMessageType type, uint id, ReadOnlySpan<byte> body)
    {
        byte[] message = new byte[HeaderLength + body.Length];
        WriteHeader(message, type, id);
        body.CopyTo(message.AsSpan(HeaderLength));
        return message;
    }

    // Puts the header in front of a message that is there but for it.
    public static void WriteHeader(Span<byte> message, SftpMessageType type, uint id)
    {
        BinaryPrimitives.WriteUInt32BigEndian(message, (uint)(message.Length - sizeof(uint)));
        message[sizeof(uint)] = (byte)type;
        BinaryPrimitives.WriteUInt32BigEndian(message[(sizeof(uint) + 1)..], id);
    }

    public static byte[] Version(uint version, params ReadOnlySpan<(string Name, string Value)> extensions)
    {
        using var body = new WireBuffer();
        foreach ((string name, string value) in extensions)
        {
            body.WriteText(name);
            body.WriteText(value);
        }

        return Message(SftpMessageType.Version, version, body.Span);
    }

    // Without a message, the text that OpenSSH has for the code.
    public static byte[] Status(uint id, SftpError code, string? message = null)
    {
        using var body = new WireBuffer();
        body.WriteUInt32((uint)code);
        body.WriteText(message ?? ((uint)code < (uint)Texts.Length ? Texts[(int)code] : "Unknown error"));
        body.WriteText("");
        return Message(SftpMessageType.Status, id, body.Span);
    }

    public static byte[] Handle(uint id, ReadOnlySpan<byte> handle) => OfString(SftpMessageType.Handle, id, handle);

    public static byte[] Data(uint id, ReadOnlySpan<byte> data) => OfString(SftpMessageType.Data, id, data);

    public static byte[] Names(uint id, params ReadOnlySpan<SftpPeerName> names)
    {
        using var body = new WireBuffer();
        body.WriteUInt32((uint)names.Length);
        foreach (SftpPeerName name in names)
        {
            body.WriteString(name.Name.Span);
            body.WriteString(SftpPeerText.Encode(name.LongName));
            WriteAttributes(body, name.Attributes);
        }

        return Message(SftpMessageType.Name, id, body.Span);
    }

    // The members that are not null, with the type among the permissions. A size or a flag that no file has goes into a Message.
    public static byte[] Attributes(uint id, SftpAttributes attributes)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        using var body = new WireBuffer();
        WriteAttributes(body, attributes);
        return Message(SftpMessageType.Attributes, id, body.Span);
    }

    private static byte[] OfString(SftpMessageType type, uint id, ReadOnlySpan<byte> value)
    {
        byte[] message = new byte[HeaderLength + sizeof(uint) + value.Length];
        WriteHeader(message, type, id);
        BinaryPrimitives.WriteUInt32BigEndian(message.AsSpan(HeaderLength), (uint)value.Length);
        value.CopyTo(message.AsSpan(HeaderLength + sizeof(uint)));
        return message;
    }

    private static void WriteAttributes(WireBuffer body, SftpAttributes? attributes)
    {
        uint type = attributes?.Type switch
        {
            SftpFileType.File => SftpPeerNode.File,
            SftpFileType.Directory => SftpPeerNode.Directory,
            SftpFileType.SymbolicLink => SftpPeerNode.Link,
            // A FIFO, 0010000.
            SftpFileType.Other => 0x1000,
            _ => 0,
        };
        bool hasOwner = attributes?.UserId is not null || attributes?.GroupId is not null;
        bool hasMode = attributes?.Permissions is not null || type != 0;
        bool hasTimes = attributes?.LastAccessTime is not null || attributes?.LastWriteTime is not null;
        body.WriteUInt32(
            (attributes?.Length is null ? 0u : 1u) | (hasOwner ? 2u : 0u) | (hasMode ? 4u : 0u) | (hasTimes ? 8u : 0u)
        );
        if (attributes?.Length is { } length)
        {
            body.WriteUInt64((ulong)length);
        }

        if (hasOwner)
        {
            body.WriteUInt32(attributes?.UserId ?? 0);
            body.WriteUInt32(attributes?.GroupId ?? 0);
        }

        if (hasMode)
        {
            body.WriteUInt32(type | (uint)(attributes?.Permissions ?? UnixFileMode.None));
        }

        if (hasTimes)
        {
            body.WriteUInt32((uint)(attributes?.LastAccessTime?.ToUnixTimeSeconds() ?? 0));
            body.WriteUInt32((uint)(attributes?.LastWriteTime?.ToUnixTimeSeconds() ?? 0));
        }
    }
}
