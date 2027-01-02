using Darkraise.Imaging;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Security;

/// <summary>What the file's encryption dictionary says.</summary>
internal sealed record EncryptionSettings
{
    internal required int Revision { get; init; }

    /// <summary>In bytes.</summary>
    internal required int KeyLength { get; init; }

    internal required byte[] Owner { get; init; }

    internal required byte[] User { get; init; }

    internal required byte[] OwnerKey { get; init; }

    internal required byte[] UserKey { get; init; }

    internal required byte[] FileId { get; init; }

    internal required int Permissions { get; init; }

    internal required bool IsMetadataEncrypted { get; init; }

    /// <summary>The ciphers by the names that streams and strings ask for them.</summary>
    internal required IReadOnlyDictionary<string, PdfCipherKind> Ciphers { get; init; }

    internal required string StreamCipher { get; init; }

    internal required string StringCipher { get; init; }

    internal required string FileCipher { get; init; }

    internal static EncryptionSettings Read(PdfDictionary dictionary, byte[] fileId)
    {
        if (dictionary.GetName("Filter") is { } filter and not "Standard")
            throw new UnsupportedFormatException($"The PDF file is encrypted for the security handler {filter}.");
        int version = dictionary.GetInt32("V"),
            revision = dictionary.GetInt32("R");
        if (version is not (1 or 2 or 4 or 5) || revision is < 2 or > 6 || (version == 5) != (revision >= 5))
            throw new UnsupportedFormatException($"The PDF file has the unknown encryption {version}, revision {revision}.");

        int bits = version switch
        {
            1 => 40,
            2 => dictionary.GetInt32("Length", 40),
            4 => GetFilterLength(),
            _ => 256,
        };
        // Some files say bytes.
        bits = bits is >= 5 and <= 16 ? bits * 8 : bits;
        if (bits % 8 != 0 || bits is < 40 or > 256)
            throw new MalformedFileException($"The PDF file is encrypted with a key of {bits} bits.");
        int hash = revision >= 5 ? 48 : 32,
            key = revision >= 5 ? 32 : 0;
        const string All = "All";
        bool hasFilters = version >= 4;
        string streams = dictionary.GetName("StmF") ?? "Identity";
        IReadOnlyDictionary<string, PdfCipherKind> ciphers = hasFilters
            ? ReadFilters(dictionary.GetDictionary("CF"))
            : new Dictionary<string, PdfCipherKind> { [All] = PdfCipherKind.Rc4 };
        int keyLength = revision == 2 && !hasFilters ? 5 : Math.Min(bits / 8, revision >= 5 ? 32 : 16);
        // The one key of the file is used with each of its ciphers.
        if (keyLength < 16 && ciphers.Values.Contains(PdfCipherKind.Aes))
            throw new MalformedFileException($"The PDF file is encrypted with AES and a key of {bits} bits.");
        return new EncryptionSettings
        {
            Revision = revision,
            KeyLength = keyLength,
            Owner = GetBytes("O", hash),
            User = GetBytes("U", hash),
            OwnerKey = GetBytes("OE", key),
            UserKey = GetBytes("UE", key),
            FileId = fileId,
            // Written as a number without a sign by some.
            Permissions = unchecked((int)(dictionary["P"] as PdfNumber ?? PdfNumber.Create(0, true)).ToInt64()),
            IsMetadataEncrypted = dictionary.GetBoolean("EncryptMetadata", true),
            Ciphers = ciphers,
            StreamCipher = hasFilters ? streams : All,
            StringCipher = hasFilters ? dictionary.GetName("StrF") ?? "Identity" : All,
            FileCipher = hasFilters ? dictionary.GetName("EFF") ?? streams : All,
        };

        // The filter says bytes or bits, and most say nothing of use for a cipher that knows only one length.
        int GetFilterLength() =>
            dictionary.GetDictionary("CF")?.GetDictionary(dictionary.GetName("StmF") ?? "") is { } filter
            && filter.GetName("CFM") == "V2"
            && filter.GetInt32("Length") is >= 5 and <= 128 and var length
                ? length < 40
                    ? length * 8
                    : length
                : 128;

        // Longer values are common, and shorter ones cannot be right.
        byte[] GetBytes(string name, int size)
        {
            if (size == 0)
                return [];
            if (dictionary[name] is not PdfString value || value.Bytes.Length < size)
                throw new MalformedFileException($"The PDF file's encryption has no usable {name}.");
            return value.Bytes[..size].ToArray();
        }
    }

    internal PdfCipherKind GetCipher(string name) => Ciphers.GetValueOrDefault(name, PdfCipherKind.None);

    internal bool IsPlain(string name) => GetCipher(name) == PdfCipherKind.None;

    private static Dictionary<string, PdfCipherKind> ReadFilters(PdfDictionary? filters)
    {
        var ciphers = new Dictionary<string, PdfCipherKind>();
        foreach (string name in filters?.Entries.Keys ?? [])
        {
            ciphers[name] = filters!.GetDictionary(name)?.GetName("CFM") switch
            {
                "V2" => PdfCipherKind.Rc4,
                "AESV2" or "AESV3" => PdfCipherKind.Aes,
                null or "None" => PdfCipherKind.None,
                { } method => throw new UnsupportedFormatException($"The PDF file is encrypted with the unknown {method}."),
            };
        }

        return ciphers;
    }
}
