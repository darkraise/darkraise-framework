using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Protection;

/// <summary>
/// What <c>META-INF/encryption.xml</c> says. Fonts that are only obscured, by one of the two ways that need no key, are read;
/// a book with anything else encrypted is refused.
/// </summary>
internal sealed class EpubEncryption
{
    internal const string DocumentPath = "META-INF/encryption.xml";
    internal const string IdpfAlgorithm = "http://www.idpf.org/2008/embedding";
    internal const string AdobeAlgorithm = "http://ns.adobe.com/pdf/enc#RC";
    private const int IdpfBytes = 1040;
    private const int AdobeBytes = 1024;
    private static readonly XNamespace s_encryption = "http://www.w3.org/2001/04/xmlenc#";

    private readonly Dictionary<string, FontMask> _masks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The algorithm of every file that is named; the path is as it is written.</summary>
    internal static IEnumerable<(string? Path, string? Algorithm)> List(XDocument document) =>
        document
            .Descendants(s_encryption + "EncryptedData")
            .Select(data =>
                (
                    (string?)
                        data.Element(s_encryption + "CipherData")?.Element(s_encryption + "CipherReference")?.Attribute("URI"),
                    (string?)data.Element(s_encryption + "EncryptionMethod")?.Attribute("Algorithm")
                )
            );

    /// <summary>Reads how the files are encrypted.</summary>
    /// <param name="document">The file that says so.</param>
    /// <param name="hasFile">Whether the archive has a file of the name.</param>
    /// <param name="normalize">Makes a path from one that is written.</param>
    /// <param name="identifiers">The identifiers of the book, the unique one first.</param>
    internal static EpubEncryption Read(
        XDocument document,
        Predicate<string> hasFile,
        Func<string, string> normalize,
        IReadOnlyList<string> identifiers
    )
    {
        var result = new EpubEncryption();
        foreach ((string? written, string? algorithm) in List(document))
        {
            if (string.IsNullOrWhiteSpace(written))
                continue;
            string path = normalize(written);
            if (!hasFile(path))
                continue;
            result._masks[path] = algorithm switch
            {
                IdpfAlgorithm => new FontMask(GetIdpfKey(identifiers is [var unique, ..] ? unique : ""), IdpfBytes),
                // Without the identifier the font stays as it is, and is shown in another.
                AdobeAlgorithm => new FontMask(GetAdobeKey(identifiers), AdobeBytes),
                _ => throw new EpubProtectedException(GetScheme(hasFile)),
            };
        }

        return result;
    }

    /// <summary>The file without its mask, or as it is when it has none.</summary>
    internal Stream Open(string path, Stream stream) =>
        _masks.TryGetValue(path, out FontMask mask) && mask.Key.Length > 0 ? new UnmaskingStream(stream, mask) : stream;

    /// <summary>The key of the IDPF's way: a digest of the identifier without its blanks.</summary>
    internal static byte[] GetIdpfKey(string identifier) =>
        // The specification says SHA-1; nothing is kept secret by it.
#pragma warning disable CA5350
        SHA1.HashData(Encoding.UTF8.GetBytes(string.Concat(identifier.Where(one => one is not (' ' or '\t' or '\r' or '\n')))));
#pragma warning restore CA5350

    /// <summary>The key of Adobe's way: the bytes of the first identifier that is a UUID.</summary>
    internal static byte[] GetAdobeKey(IEnumerable<string> identifiers)
    {
        foreach (string identifier in identifiers)
        {
            string digits = identifier.Trim();
            if (digits.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase))
                digits = digits["urn:uuid:".Length..];
            if (Guid.TryParse(digits, out Guid id))
                return id.ToByteArray(bigEndian: true);
        }

        return [];
    }

    private static string GetScheme(Predicate<string> hasFile) =>
        hasFile("META-INF/license.lcpl") ? "Readium LCP"
        : hasFile("META-INF/rights.xml") ? "Adobe ADEPT"
        : hasFile("META-INF/sinf.xml") ? "Apple FairPlay"
        : "an unknown encryption";

    private readonly record struct FontMask(byte[] Key, int Length);

    private sealed class UnmaskingStream(Stream inner, FontMask mask) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            Unmask(buffer[..read]);
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Unmask(buffer.Span[..read]);
            return read;
        }

        public override int ReadByte()
        {
            Span<byte> one = stackalloc byte[1];
            return Read(one) == 0 ? -1 : one[0];
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        private void Unmask(Span<byte> bytes)
        {
            for (int i = 0; i < bytes.Length && _position + i < mask.Length; i++)
                bytes[i] ^= mask.Key[(int)((_position + i) % mask.Key.Length)];
            _position += bytes.Length;
        }
    }
}
