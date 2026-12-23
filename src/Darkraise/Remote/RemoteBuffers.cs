using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote;

// Every buffer the module sizes from a number of a peer or a file comes from here, so a test or a fuzz target sees each
// request before it is granted. The hook is thread-static: it sees nothing that a loop on another thread rents.
[Experimental("DRREMOTE001")]
internal static class RemoteBuffers
{
    [ThreadStatic]
    internal static Action<long>? RequestedForTests;

    public static byte[] Rent(int length)
    {
        RequestedForTests?.Invoke(length);
        return ArrayPool<byte>.Shared.Rent(length);
    }

    // `clear` is for a buffer that held a secret or decrypted bytes: the pool hands it on as it is.
    public static void Return(byte[] buffer, bool clear = false) => ArrayPool<byte>.Shared.Return(buffer, clear);
}
