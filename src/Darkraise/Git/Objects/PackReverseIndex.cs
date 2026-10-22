using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Darkraise.Git.Objects;

// git's .rev file beside a pack index: the index position of every object, in pack (offset) order. The layout is
// "RIDX", version 1, hash id 1 (SHA-1), one 4-byte big-endian index position per object, the pack checksum, and the
// SHA-1 of everything before it.
internal sealed class PackReverseIndex
{
    private const int HeaderLength = 12;
    private const uint SupportedVersion = 1;
    private const uint Sha1HashId = 1;
    private static ReadOnlySpan<byte> Magic => "RIDX"u8;

    private readonly byte[] _data;

    private PackReverseIndex(byte[] data) => _data = data;

    public int Position(int packPosition) =>
        (int)BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(HeaderLength + packPosition * 4));

    public static PackReverseIndex? TryRead(string path, PackIndex index)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(index);

        byte[] data;
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1
            );
            if (stream.Length != ExpectedLength(index.Count))
                return null;
            data = new byte[stream.Length];
            stream.ReadExactly(data);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return IsValid(data, index) ? new PackReverseIndex(data) : null;
    }

    public static bool IsValid(ReadOnlySpan<byte> data, PackIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var count = index.Count;
        if (
            data.Length != ExpectedLength(count)
            || !data[..4].SequenceEqual(Magic)
            || BinaryPrimitives.ReadUInt32BigEndian(data[4..]) != SupportedVersion
            || BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != Sha1HashId
            || !data.Slice(data.Length - 2 * ObjectId.Length, ObjectId.Length).SequenceEqual(index.PackChecksum)
        )
            return false;

        Span<byte> checksum = stackalloc byte[ObjectId.Length];
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(data[..^ObjectId.Length]);
        sha1.GetHashAndReset(checksum);
        if (!checksum.SequenceEqual(data[^ObjectId.Length..]))
            return false;

        // An out-of-range position would read past the index's tables, and offsets out of pack order would give an
        // entry an end before its start. Strictly rising offsets also prove the positions are a permutation.
        long previous = -1;
        for (var i = 0; i < count; i++)
        {
            var position = BinaryPrimitives.ReadUInt32BigEndian(data[(HeaderLength + i * 4)..]);
            if (position >= (uint)count)
                return false;
            var offset = index.OffsetAt((int)position);
            if (offset <= previous)
                return false;
            previous = offset;
        }
        return true;
    }

    private static long ExpectedLength(int count) => HeaderLength + count * 4L + 2L * ObjectId.Length;
}
