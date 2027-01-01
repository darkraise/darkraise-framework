using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Archives.Compression;
using Darkraise.Archives.Reading;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.SevenZip;

/// <summary>The encryption of 7z: AES-256 in chained blocks, with a key that SHA-256 makes of the password.</summary>
internal sealed class SevenZipCrypto(string? password)
{
    /// <summary>What 7-Zip itself accepts; it writes 19.</summary>
    private const int MaxPower = 24;

    private readonly Dictionary<string, byte[]> _keys = [];

    internal Stream Open(Stream input, byte[] properties, WorkBudget work)
    {
        if (password is null)
            throw ArchivePasswordException.Of(null);
        if (properties.Length == 0)
            throw Damaged();
        int first = properties[0],
            power = first & 0x3F;
        ReadOnlySpan<byte> salt = [],
            vector = [];
        if ((first & 0xC0) != 0)
        {
            if (properties.Length < 2)
                throw Damaged();
            int salts = (first >> 7) + (properties[1] >> 4),
                vectors = ((first >> 6) & 1) + (properties[1] & 15);
            if (properties.Length < 2 + salts + vectors)
                throw Damaged();
            salt = properties.AsSpan(2, salts);
            vector = properties.AsSpan(2 + salts, vectors);
        }

        byte[] start = new byte[16];
        vector.CopyTo(start);
        return new AesStream(input, KeyOf(power, salt, work), start);
    }

    private static MalformedFileException Damaged() => new("The 7z archive does not say well how it is encrypted.");

    private byte[] KeyOf(int power, ReadOnlySpan<byte> salt, WorkBudget work)
    {
        string name = $"{power}/{Convert.ToHexString(salt)}";
        if (_keys.TryGetValue(name, out byte[]? known))
            return known;
        byte[] secret = Encoding.Unicode.GetBytes(password!);
        byte[] key = new byte[32];
        if (power == 0x3F)
        {
            byte[] both = [.. salt, .. secret];
            both.AsSpan(0, Math.Min(32, both.Length)).CopyTo(key);
        }
        else
        {
            if (power > MaxPower)
                throw new LimitExceededException($"The key of the 7z archive takes 2^{power} rounds.");
            Derive(power, salt, secret, key, work);
        }

        _keys[name] = key;
        return key;
    }

    private static void Derive(int power, ReadOnlySpan<byte> salt, byte[] secret, byte[] key, WorkBudget work)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int round = salt.Length + secret.Length + 8,
            rounds = Math.Min(1 << power, Math.Max(1, (1 << 14) / round));
        byte[] batch = new byte[round * rounds];
        for (int i = 0; i < rounds; i++)
        {
            salt.CopyTo(batch.AsSpan(i * round));
            secret.CopyTo(batch, (i * round) + salt.Length);
        }

        for (long done = 0, all = 1L << power; done < all; )
        {
            work.ThrowIfCancelled();
            int count = (int)Math.Min(rounds, all - done);
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteInt64LittleEndian(batch.AsSpan(((i + 1) * round) - 8), done + i);
            hash.AppendData(batch, 0, count * round);
            done += count;
        }

        hash.GetHashAndReset(key);
    }

    private sealed class AesStream : DecodingStream
    {
        private readonly Stream _input;
        private readonly Aes _aes;
        private readonly byte[] _vector;
        private readonly byte[] _cipher = new byte[1 << 15];
        private readonly byte[] _plain = new byte[1 << 15];
        private int _start;
        private int _end;

        internal AesStream(Stream input, byte[] key, byte[] vector)
        {
            _input = input;
            _vector = vector;
            _aes = Aes.Create();
            _aes.Key = key;
        }

        public override int Read(Span<byte> buffer)
        {
            if (_start == _end && !Fill())
                return 0;
            int count = Math.Min(buffer.Length, _end - _start);
            _plain.AsSpan(_start, count).CopyTo(buffer);
            _start += count;
            return count;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _aes.Dispose();
            base.Dispose(disposing);
        }

        private bool Fill()
        {
            int count = _input.ReadAtLeast(_cipher, _cipher.Length, throwOnEndOfStream: false);
            if (count == 0)
                return false;
            if ((count & 15) != 0)
                throw ByteFeed.Truncated();
            _aes.DecryptCbc(_cipher.AsSpan(0, count), _vector, _plain, PaddingMode.None);
            _cipher.AsSpan(count - 16, 16).CopyTo(_vector);
            (_start, _end) = (0, count);
            return true;
        }
    }
}
