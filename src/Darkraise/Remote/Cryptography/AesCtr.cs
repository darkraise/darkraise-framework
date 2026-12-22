using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// AES in counter mode (NIST SP 800-38A section 6.5), which .NET does not offer: SSH's aes128-ctr and aes256-ctr (RFC 4344
// section 4). The counter is one 128-bit big-endian number that wraps. The keystream runs on from call to call, from the
// middle of a block too, because a connection has one keystream per direction and not one per packet. Encrypting and
// decrypting are the same operation.
// The platform's AES encrypts the counters, through a transform that is kept, because its one-shot methods allocate. One
// instance serves one direction, one call at a time. Dispose counts as a call, because it clears the keystream: a call that
// it overtook would leave its data in the clear.
internal sealed class AesCtr : IDisposable
{
    internal const int BlockSize = 16;

    // The counters encrypted by one call into the platform, enough that the call itself hardly counts.
    private const int BatchSize = 256 * BlockSize;

    private readonly Aes _aes;
    private readonly ICryptoTransform _encryptor;

    // Pinned, because a garbage collection that moved it would leave a copy that Dispose cannot clear.
    private readonly byte[] _keystream = GC.AllocateArray<byte>(BatchSize, pinned: true);

    // Where the keystream not used yet starts; at its end a new batch is due.
    private int _position = BatchSize;

    // The first counter of the next batch.
    private UInt128 _counter;
    private bool _disposed;

    internal AesCtr(ReadOnlySpan<byte> key, ReadOnlySpan<byte> counter)
    {
        if (key.Length is not (16 or 24 or 32))
        {
            throw new ArgumentException("An AES key has 16, 24 or 32 bytes.", nameof(key));
        }

        if (counter.Length != BlockSize)
        {
            throw new ArgumentException("A counter has 16 bytes.", nameof(counter));
        }

        _counter = BinaryPrimitives.ReadUInt128BigEndian(counter);
        _aes = Aes.Create();
        _aes.Mode = CipherMode.ECB;
        _aes.Padding = PaddingMode.None;
        _aes.SetKey(key);
        _encryptor = _aes.CreateEncryptor();
    }

    // Encrypts or decrypts in place.
    internal void Transform(Span<byte> data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (!data.IsEmpty)
        {
            if (_position == BatchSize)
            {
                NextBatch();
            }

            int count = Math.Min(data.Length, BatchSize - _position);
            Xor(data[..count], _keystream.AsSpan(_position, count));
            _position += count;
            data = data[count..];
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _encryptor.Dispose();
        _aes.Dispose();
        CryptographicOperations.ZeroMemory(_keystream);
        _counter = 0;
    }

    // The counters are written into the keystream's own buffer and encrypted there.
    private void NextBatch()
    {
        UInt128 counter = _counter;
        for (Span<byte> blocks = _keystream; !blocks.IsEmpty; blocks = blocks[BlockSize..])
        {
            BinaryPrimitives.WriteUInt128BigEndian(blocks, counter);
            counter++;
        }

        _counter = counter;
        _encryptor.TransformBlock(_keystream, 0, BatchSize, _keystream, 0);
        _position = 0;
    }

    private static void Xor(Span<byte> data, ReadOnlySpan<byte> keystream)
    {
        Span<ulong> words = MemoryMarshal.Cast<byte, ulong>(data);
        ReadOnlySpan<ulong> keystreamWords = MemoryMarshal.Cast<byte, ulong>(keystream);
        for (int i = 0; i < words.Length; i++)
        {
            words[i] ^= keystreamWords[i];
        }

        for (int i = words.Length * sizeof(ulong); i < data.Length; i++)
        {
            data[i] ^= keystream[i];
        }
    }
}
