using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// Memory for a key file and for what is made of it: the file, its decoded form, a derived key, a decrypted section, a number
// of a private key. It is pinned, because a garbage collection that moved it would leave a copy that nobody can clear, and
// Dispose clears it. It does not come from RemoteBuffers, whose pool gives arrays that move and are longer than asked for,
// but it tells that class's hook its size, for the size comes from a file.
[Experimental("DRREMOTE001")]
internal sealed class SecretBuffer : IDisposable
{
    // Sees the array of each buffer made on this thread, so that a test can look at all of them after they were disposed.
    [ThreadStatic]
    internal static Action<byte[]>? CreatedForTests;

    // The same for each buffer made in the flow that set it: a login makes its buffers on the threads of the pool.
    internal static readonly AsyncLocal<Action<byte[]>?> CreatedInFlowForTests = new();

    public SecretBuffer(int length)
    {
        RemoteBuffers.RequestedForTests?.Invoke(length);
        Bytes = GC.AllocateArray<byte>(length, pinned: true);
        Length = length;
        CreatedForTests?.Invoke(Bytes);
        CreatedInFlowForTests.Value?.Invoke(Bytes);
    }

    // The whole array, for RSAParameters and ECParameters, which take arrays of the exact size.
    public byte[] Bytes { get; }

    // How much of the array is in use.
    public int Length { get; private set; }

    public Span<byte> Span => Bytes.AsSpan(0, Length);

    public Memory<byte> Memory => Bytes.AsMemory(0, Length);

    // A big-endian number at the right end of a buffer of exactly this size.
    public static SecretBuffer Padded(ReadOnlySpan<byte> number, int size)
    {
        number = number.TrimStart((byte)0);
        if (number.Length > size)
        {
            throw KeyFileErrors.Malformed("A number of the private key is longer than the key allows.");
        }

        var padded = new SecretBuffer(size);
        number.CopyTo(padded.Span[(size - number.Length)..]);
        return padded;
    }

    public void Shorten(int length)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, Length);
        Length = length;
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(Bytes);
}
