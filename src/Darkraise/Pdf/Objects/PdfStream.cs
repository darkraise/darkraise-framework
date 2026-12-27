using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Filters;
using Darkraise.Pdf.Security;

namespace Darkraise.Pdf.Objects;

/// <summary>A dictionary with data, which stays in the file until it is asked for.</summary>
internal sealed class PdfStream(PdfDictionary dictionary, IByteSource source, long offset, long length, PdfCipher? cipher)
    : PdfObject
{
    internal PdfDictionary Dictionary => dictionary;

    /// <summary>How many bytes it takes in the file.</summary>
    internal long Length => length;

    /// <summary>Whether another stream has its bytes at the same place, of a file that is the same up to there.</summary>
    internal bool IsAt(PdfStream other) => other.Start == offset && other.Length == length;

    private long Start => offset;

    /// <summary>The bytes of the file, decrypted but packed as they are.</summary>
    internal byte[] ReadRaw(PdfWork work)
    {
        if (length > Array.MaxLength)
            throw new ImageLimitExceededException($"A stream of the PDF file has {length} bytes.");
        work.Charge(length);
        byte[] bytes = new byte[length];
        int done = 0;
        while (done < bytes.Length)
        {
            int read = source.ReadAt(offset + done, bytes.AsSpan(done));
            if (read == 0)
                throw new MalformedFileException("The PDF file became shorter while it was read.");
            done += read;
        }

        return cipher?.Decrypt(bytes) ?? bytes;
    }

    /// <summary>The bytes with every filter undone but those that make pictures.</summary>
    internal PdfStreamData Decode(PdfWork work, long maxBytes, CancellationToken cancellationToken = default) =>
        StreamDecoder.Decode(ReadRaw(work), dictionary, work, maxBytes, cancellationToken);

    /// <summary>The bytes; none when a filter is not known.</summary>
    internal ReadOnlyMemory<byte> DecodeKnown(PdfWork work, long maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            return Decode(work, maxBytes, cancellationToken).Bytes;
        }
        catch (UnsupportedFormatException)
        {
            return default;
        }
    }
}
