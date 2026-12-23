using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// The handles of one session. As sftp-server's they are four bytes with a number, and the number of the one closed last is the
// next one given out: a client that goes on using a closed handle gets hold of another file.
[Experimental("DRREMOTE001")]
internal sealed class SftpServerPeerHandles
{
    // The 1,024 files that a process may have open on most systems, less five for the server itself.
    public const int Most = 1019;

    private readonly Lock _gate = new();
    private readonly List<SftpServerPeerHandle?> _handles = [];
    private readonly Stack<int> _free = new();

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _handles.Count - _free.Count;
            }
        }
    }

    public byte[] Add(SftpServerPeerHandle handle)
    {
        byte[] value = new byte[sizeof(uint)];
        lock (_gate)
        {
            if (!_free.TryPop(out int number))
            {
                number = _handles.Count;
                _handles.Add(null);
            }

            _handles[number] = handle;
            BinaryPrimitives.WriteInt32BigEndian(value, number);
            return value;
        }
    }

    // Null: nothing is open under this number, or what the client sent was none of four bytes.
    public SftpServerPeerHandle? Find(uint? number)
    {
        lock (_gate)
        {
            return number is { } index && index < _handles.Count ? _handles[(int)index] : null;
        }
    }

    public bool Close(uint? number)
    {
        lock (_gate)
        {
            if (number is not { } index || Find(index) is null)
            {
                return false;
            }

            _handles[(int)index] = null;
            _free.Push((int)index);
            return true;
        }
    }
}
