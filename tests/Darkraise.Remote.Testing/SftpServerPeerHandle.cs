using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Remote.Testing;

// What a handle stands for: the node that an OPEN opened, or the names that an OPENDIR found.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerHandle
{
    private readonly string[] _names = [];
    private readonly SftpOpenFlags _flags;
    private int _next;

    public SftpServerPeerHandle(string path, SftpPeerNode node, SftpOpenFlags flags)
    {
        Path = path;
        Node = node;
        _flags = flags;
    }

    public SftpServerPeerHandle(string path, string[] names)
    {
        Path = path;
        _names = names;
    }

    // As the client wrote it.
    public string Path { get; }

    // Null for a directory that is listed.
    public SftpPeerNode? Node { get; }

    public bool Writes => _flags.HasFlag(SftpOpenFlags.Write);

    // An OPEN with neither flag reads.
    public bool Reads => _flags.HasFlag(SftpOpenFlags.Read) || !Writes;

    public bool Appends => _flags.HasFlag(SftpOpenFlags.Append);

    // The next name of a listing, null behind the last.
    public string? TakeName()
    {
        int index = Interlocked.Increment(ref _next) - 1;
        return index < _names.Length ? _names[index] : null;
    }
}
