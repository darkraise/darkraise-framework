using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// One message of the client, INIT included, read when it arrives.
[Experimental("DRREMOTE001")]
internal sealed class SftpPeerRequest
{
    private readonly SftpServerPeerProgram _program;
    private readonly Lock _gate = new();
    private ReadOnlyMemory<byte> _body;

    // The buffer that a WRITE came in. It goes back to the pool when the bytes are written, and stays away from it when that
    // never happens.
    private byte[]? _rented;
    private int _dataStart;
    private int _isServed;

    internal SftpPeerRequest(
        SftpServerPeerProgram program,
        SftpMessageType type,
        uint id,
        ReadOnlyMemory<byte> body,
        byte[]? rented = null
    )
    {
        _program = program;
        _body = body;
        _rented = rented;
        Type = type;
        Id = id;
        try
        {
            Read();
        }
        catch (RemoteProtocolException e)
        {
            Breach = $"{type}: {e.Message}";
        }
    }

    public SftpMessageType Type { get; }

    // For an INIT, the version.
    public uint Id { get; }

    // The name of an EXTENDED request.
    public string? Extension { get; private set; }

    // The path it names, or the one that its handle was opened with. The first of two.
    public string? Path { get; private set; }

    // The second path of a RENAME, a SYMLINK, a posix-rename or a hardlink, in the order of the message.
    public string? NewPath { get; private set; }

    // Of a READ, a WRITE and a copy-data: where it starts to read or write.
    public long Offset { get; private set; }

    // How many bytes a READ asks for, a WRITE brings or a copy-data shall copy.
    public int Length { get; private set; }

    // What stands behind the id. Once it was served, a WRITE keeps the handle, the offset and the length of its data alone.
    public ReadOnlyMemory<byte> Body
    {
        get
        {
            lock (_gate)
            {
                return _body;
            }
        }
    }

    // What is wrong with it: a server ends the session when it comes to such a message.
    internal string? Breach { get; set; }

    // What an EXTENDED request is, if the server has it.
    internal SftpExtensions Asked { get; private set; }

    // The number in its handle, null when that is none of this server's. The second one is copy-data's.
    internal uint? Handle { get; private set; }

    internal uint? TargetHandle { get; private set; }

    internal long TargetOffset { get; private set; }

    internal ulong CopyLength { get; private set; }

    internal SftpOpenFlags Flags { get; private set; }

    internal SftpPeerChanges Changes { get; private set; }

    internal string UserName { get; private set; } = "";

    internal uint[] UserIds { get; private set; } = [];

    internal uint[] GroupIds { get; private set; } = [];

    // What a WRITE brings, until it was served.
    internal ReadOnlySpan<byte> Data => _body.Span.Slice(_dataStart, Length);

    // What it holds of MostInFlight.
    internal int Share => Type is SftpMessageType.Read or SftpMessageType.Write ? Length : 0;

    // Sends the answer. Null until there is one, and an empty action when this one stays silent or waits for its After.
    internal Action? Answer { get; set; }

    // Does what was asked, once, and returns the server's own answer, a whole message. Inside the script or later, from any
    // thread.
    public byte[] Serve()
    {
        SftpPeerReply reply = Carry();
        byte[] message = reply.Message.ToArray();
        reply.Release();
        return message;
    }

    internal SftpPeerReply Carry()
    {
        if (Interlocked.Exchange(ref _isServed, 1) != 0)
        {
            throw new InvalidOperationException($"The server did this {Type} already.");
        }

        SftpPeerReply reply = _program.Serve(this);
        if (_rented is { } rented)
        {
            lock (_gate)
            {
                _body = _body[.._dataStart].ToArray();
            }

            _rented = null;
            ArrayPool<byte>.Shared.Return(rented);
        }

        return reply;
    }

    private static uint? HandleOf(ReadOnlySpan<byte> value) =>
        value.Length == sizeof(uint) ? BinaryPrimitives.ReadUInt32BigEndian(value) : null;

    // sftp-server drops a NUL at the end and ends at any other.
    private static string ReadPath(ref WireReader reader)
    {
        ReadOnlySpan<byte> path = reader.ReadString();
        int nul = path.IndexOf((byte)0);
        if (nul >= 0 && nul < path.Length - 1)
        {
            throw new RemoteProtocolException("A path in it holds a NUL.");
        }

        return SftpPeerText.Decode(nul < 0 ? path : path[..nul]);
    }

    private static uint[] ReadIds(ref WireReader reader)
    {
        var ids = new WireReader(reader.ReadString(), "A list of ids");
        uint[] list = new uint[ids.Remaining / sizeof(uint)];
        for (int i = 0; i < list.Length; i++)
        {
            list[i] = ids.ReadUInt32();
        }

        ids.ExpectEnd();
        return list;
    }

    private void Read()
    {
        var reader = new WireReader(_body.Span, "The message");
        switch (Type)
        {
            case SftpMessageType.Open:
                Path = ReadPath(ref reader);
                Flags = (SftpOpenFlags)reader.ReadUInt32();
                Changes = SftpPeerChanges.Read(ref reader);
                break;
            case SftpMessageType.Close or SftpMessageType.FStat or SftpMessageType.ReadDir:
                ReadHandle(ref reader);
                break;
            case SftpMessageType.Read:
                ReadHandle(ref reader);
                Offset = (long)reader.ReadUInt64();
                Length = (int)Math.Min(reader.ReadUInt32(), int.MaxValue);
                break;
            case SftpMessageType.Write:
                ReadHandle(ref reader);
                Offset = (long)reader.ReadUInt64();
                Length = reader.ReadString().Length;
                _dataStart = _body.Length - reader.Remaining - Length;
                break;
            case SftpMessageType.FSetStat:
                ReadHandle(ref reader);
                Changes = SftpPeerChanges.Read(ref reader);
                break;
            case SftpMessageType.SetStat or SftpMessageType.MkDir:
                Path = ReadPath(ref reader);
                Changes = SftpPeerChanges.Read(ref reader);
                break;
            case SftpMessageType.LStat
            or SftpMessageType.Stat
            or SftpMessageType.OpenDir
            or SftpMessageType.Remove
            or SftpMessageType.RmDir
            or SftpMessageType.RealPath
            or SftpMessageType.ReadLink:
                Path = ReadPath(ref reader);
                break;
            case SftpMessageType.Rename or SftpMessageType.SymLink:
                Path = ReadPath(ref reader);
                NewPath = ReadPath(ref reader);
                break;
            case SftpMessageType.Extended:
                Extension = reader.ReadText();
                Asked = _program.Find(Extension);
                ReadExtended(ref reader);
                break;
        }
    }

    private void ReadExtended(ref WireReader reader)
    {
        switch (Asked)
        {
            case SftpExtensions.PosixRename or SftpExtensions.HardLink:
                Path = ReadPath(ref reader);
                NewPath = ReadPath(ref reader);
                break;
            case SftpExtensions.StatVfs or SftpExtensions.ExpandPath:
                Path = ReadPath(ref reader);
                break;
            case SftpExtensions.FStatVfs or SftpExtensions.FSync:
                ReadHandle(ref reader);
                break;
            case SftpExtensions.LSetStat:
                Path = ReadPath(ref reader);
                Changes = SftpPeerChanges.Read(ref reader);
                break;
            case SftpExtensions.CopyData:
                ReadHandle(ref reader);
                Offset = (long)reader.ReadUInt64();
                CopyLength = reader.ReadUInt64();
                Length = (int)Math.Min(CopyLength, int.MaxValue);
                TargetHandle = HandleOf(reader.ReadString());
                TargetOffset = (long)reader.ReadUInt64();
                break;
            case SftpExtensions.HomeDirectory:
                UserName = ReadPath(ref reader);
                break;
            case SftpExtensions.UsersGroupsById:
                UserIds = ReadIds(ref reader);
                GroupIds = ReadIds(ref reader);
                break;
        }
    }

    private void ReadHandle(ref WireReader reader)
    {
        Handle = HandleOf(reader.ReadString());
        Path = _program.Handles.Find(Handle)?.Path;
    }
}
