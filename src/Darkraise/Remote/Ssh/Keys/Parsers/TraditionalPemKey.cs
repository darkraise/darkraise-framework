using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The encrypted form that OpenSSL had for a PEM key before PKCS#8. Two header lines of RFC 1421 stand between the label and the
// data and name the cipher and its IV:
//   Proc-Type: 4,ENCRYPTED
//   DEK-Info: AES-128-CBC,8E3A5C0C2E6A0E6F5D0D6C5C8B9A7F10
// The cipher's key is MD5 over the passphrase and the first half of the IV, once, which slows nobody down who guesses. It is read
// all the same, because every key that ssh-keygen made with a passphrase before 2018 is such a file, and only read. This class is
// the one place of the module that may name MD5, by the allow list of guard rule RG6.
[Experimental("DRREMOTE001")]
internal static class TraditionalPemKey
{
    private const int SaltSize = 8;
    private const int DigestSize = 16;

    private static ReadOnlySpan<byte> Begin => "-----BEGIN "u8;

    private static ReadOnlySpan<byte> End => "-----END "u8;

    private static ReadOnlySpan<byte> Dashes => "-----"u8;

    private static ReadOnlySpan<byte> ProcType => "Proc-Type:"u8;

    private static ReadOnlySpan<byte> WhiteSpace => " \t\r\n"u8;

    // Finds a block with such lines, which RFC 7468 does not know, so that PemEncoding passes it over. `length` is how far into
    // the text the block ends. Neither the lines nor base64 hold five dashes, so the next ones end the block or the search in it.
    public static bool TryFind(ReadOnlySpan<byte> text, out PemBlock block, out int length)
    {
        block = default;
        length = 0;
        int begin;
        while ((begin = text[length..].IndexOf(Begin)) >= 0)
        {
            length += begin + Begin.Length;
            int labelLength = text[length..].IndexOf(Dashes);
            if (labelLength < 0)
            {
                return false;
            }

            ReadOnlySpan<byte> label = text.Slice(length, labelLength);
            int bodyStart = length + labelLength + Dashes.Length;
            int bodyLength = text[bodyStart..].IndexOf(Dashes);
            if (bodyLength < 0)
            {
                return false;
            }

            ReadOnlySpan<byte> body = text.Slice(bodyStart, bodyLength).TrimStart(WhiteSpace);
            ReadOnlySpan<byte> end = text[(bodyStart + bodyLength)..];
            if (
                body.StartsWith(ProcType)
                && end.StartsWith(End)
                && end[End.Length..].StartsWith(label)
                && end[(End.Length + label.Length)..].StartsWith(Dashes)
            )
            {
                int headersLength = HeadersLength(body);
                block = new PemBlock
                {
                    Label = label,
                    Headers = body[..headersLength],
                    Data = body[headersLength..],
                };
                length = bodyStart + bodyLength + End.Length + label.Length + Dashes.Length;
                return true;
            }
        }

        return false;
    }

    // The PKCS#1 or SEC 1 structure inside. Everything that can be refused without the passphrase is refused before one is asked
    // for.
    public static SecretBuffer Decrypt(ReadOnlySpan<byte> headers, ReadOnlySpan<byte> data, RemoteSecret? passphrase)
    {
        Span<byte> iv = stackalloc byte[PemCipher.BlockSize];
        using var key = new SecretBuffer(ReadHeaders(headers, iv));
        PemCipher.CheckLength(data);
        if (passphrase is null)
        {
            throw KeyFileErrors.PassphraseRequired();
        }

        DeriveKey(passphrase.Span, iv[..SaltSize], key.Span);
        return PemCipher.Decrypt(key.Span, iv, data);
    }

    // The header lines go up to the first empty one, which counts as one of them.
    private static int HeadersLength(ReadOnlySpan<byte> body)
    {
        int at = 0;
        while (at < body.Length)
        {
            int lineLength = body[at..].IndexOf((byte)'\n');
            if (lineLength < 0)
            {
                return body.Length;
            }

            bool isEmpty = body.Slice(at, lineLength).Trim(WhiteSpace).IsEmpty;
            at += lineLength + 1;
            if (isEmpty)
            {
                break;
            }
        }

        return at;
    }

    // Writes the IV and returns the size of the cipher's key.
    private static int ReadHeaders(ReadOnlySpan<byte> headers, Span<byte> iv)
    {
        bool isEncrypted = false;
        ReadOnlySpan<byte> info = [];
        foreach (Range range in headers.Split((byte)'\n'))
        {
            ReadOnlySpan<byte> line = headers[range];
            int colon = line.IndexOf((byte)':');
            if (colon < 0)
            {
                continue;
            }

            ReadOnlySpan<byte> name = line[..colon].Trim(WhiteSpace);
            ReadOnlySpan<byte> value = line[(colon + 1)..].Trim(WhiteSpace);
            if (name.SequenceEqual("Proc-Type"u8))
            {
                isEncrypted = value.StartsWith("4,"u8) && value.EndsWith("ENCRYPTED"u8);
            }
            else if (name.SequenceEqual("DEK-Info"u8))
            {
                info = value;
            }
        }

        if (!isEncrypted || info.IsEmpty)
        {
            throw KeyFileErrors.Malformed("The header lines of the key file do not say how it is encrypted.");
        }

        int comma = info.IndexOf((byte)',');
        ReadOnlySpan<byte> cipher = (comma < 0 ? info : info[..comma]).Trim(WhiteSpace);
        int keySize =
            cipher.SequenceEqual("AES-128-CBC"u8) ? 16
            : cipher.SequenceEqual("AES-192-CBC"u8) ? 24
            : cipher.SequenceEqual("AES-256-CBC"u8) ? 32
            : throw KeyFileErrors.Unsupported("The encryption of the key file", cipher);

        ReadOnlySpan<byte> digits = comma < 0 ? [] : info[(comma + 1)..].Trim(WhiteSpace);
        if (digits.Length != 2 * iv.Length || Convert.FromHexString(digits, iv, out _, out _) != OperationStatus.Done)
        {
            throw KeyFileErrors.Malformed("The key file's IV is not 32 hexadecimal digits.");
        }

        return keySize;
    }

    // OpenSSL's EVP_BytesToKey with a count of one: each digest is over the one before it, the passphrase and the salt, and the
    // key is as much of the digests, one after another, as it needs.
    private static void DeriveKey(ReadOnlySpan<byte> passphrase, ReadOnlySpan<byte> salt, Span<byte> key)
    {
        using var input = new SecretBuffer(DigestSize + passphrase.Length + salt.Length);
        passphrase.CopyTo(input.Span[DigestSize..]);
        salt.CopyTo(input.Span[(DigestSize + passphrase.Length)..]);
        Span<byte> digest = stackalloc byte[DigestSize];
        try
        {
            // The first digest has none before it.
            int start = DigestSize;
            while (true)
            {
#pragma warning disable CA5351 // The format derives its key with MD5, and a file that is encrypted so opens no other way.
                MD5.HashData(input.Span[start..], digest);
#pragma warning restore CA5351
                int count = Math.Min(DigestSize, key.Length);
                digest[..count].CopyTo(key);
                key = key[count..];
                if (key.IsEmpty)
                {
                    break;
                }

                digest.CopyTo(input.Span);
                start = 0;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(digest);
        }
    }
}
