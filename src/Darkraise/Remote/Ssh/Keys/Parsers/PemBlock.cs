using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// One block of a PEM file. All of it is a part of the file's own bytes: a key never becomes a string, which cannot be cleared.
[Experimental("DRREMOTE001")]
internal readonly ref struct PemBlock
{
    // What stands between BEGIN and the dashes.
    public ReadOnlySpan<byte> Label { get; init; }

    // The lines of RFC 1421 in front of the data, which only the traditional encrypted form has. Empty in any other block.
    public ReadOnlySpan<byte> Headers { get; init; }

    // Base64, with the line ends.
    public ReadOnlySpan<byte> Data { get; init; }

    // The first block whose label names a private key, else the first of all, whose label a refusal can name. In front of a
    // key there may be the parameters of its curve, which openssl writes there, or a certificate.
    public static bool TryFind(ReadOnlySpan<byte> file, out PemBlock block)
    {
        block = default;
        bool isAny = false;
        while (true)
        {
            // PemEncoding passes the traditional blocks over, so those in front of its own block come first. It is asked once
            // for all of them, because a file may be full of them and each search goes over the rest of the file.
            bool isNext = PemEncoding.TryFindUtf8(file, out PemFields fields);
            ReadOnlySpan<byte> passedOver = isNext ? file[..fields.Location.Start] : file;
            while (TraditionalPemKey.TryFind(passedOver, out PemBlock traditional, out int length))
            {
                if (Keep(traditional, ref block, ref isAny))
                {
                    return true;
                }

                passedOver = passedOver[length..];
            }

            if (!isNext)
            {
                return isAny;
            }

            var next = new PemBlock { Label = file[fields.Label], Data = file[fields.Base64Data] };
            if (Keep(next, ref block, ref isAny))
            {
                return true;
            }

            file = file[fields.Location.End..];
        }
    }

    public SecretBuffer Decode()
    {
        var content = new SecretBuffer(Base64.GetMaxDecodedFromUtf8Length(Data.Length));
        if (Base64.DecodeFromUtf8(Data, content.Span, out _, out int written) != OperationStatus.Done)
        {
            content.Dispose();
            throw KeyFileErrors.Malformed("The key file's PEM block does not hold base64.");
        }

        content.Shorten(written);
        return content;
    }

    // Keeps the first block of all, and one that names a private key, with which the search is over.
    private static bool Keep(PemBlock candidate, ref PemBlock block, ref bool isAny)
    {
        bool isPrivateKey = candidate.Label.EndsWith("PRIVATE KEY"u8);
        if (isPrivateKey || !isAny)
        {
            block = candidate;
            isAny = true;
        }

        return isPrivateKey;
    }
}
