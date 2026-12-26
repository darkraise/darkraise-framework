using System.Buffers.Binary;
using System.Text;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Security;

/// <summary>The key of an encrypted file, and what each object is decrypted with.</summary>
internal sealed class PdfSecurity
{
    private readonly EncryptionSettings _settings;
    private readonly byte[]? _key;

    private PdfSecurity(EncryptionSettings settings, byte[]? key, bool isOwner)
    {
        _settings = settings;
        _key = key;
        IsOwner = isOwner;
    }

    /// <summary>Whether the password was the owner's, who may do everything.</summary>
    internal bool IsOwner { get; }

    internal int Permissions => _settings.Permissions;

    /// <summary>Opens an encrypted file.</summary>
    /// <exception cref="PdfPasswordException">The password is wrong.</exception>
    internal static PdfSecurity Open(PdfDictionary dictionary, byte[] fileId, string password)
    {
        EncryptionSettings settings = EncryptionSettings.Read(dictionary, fileId);
        var check = new PasswordCheck(settings);
        foreach (byte[] candidate in Encode(password, settings.Revision))
        {
            if (check.FindKey(candidate, out bool isOwner) is { } key)
                return new PdfSecurity(settings, key, isOwner);
        }

        // Of a file whose attachments alone are encrypted, the rest is there for everyone.
        if (password.Length == 0 && settings.IsPlain(settings.StreamCipher) && settings.IsPlain(settings.StringCipher))
            return new PdfSecurity(settings, null, false);
        throw new PdfPasswordException(password.Length > 0);
    }

    internal PdfCipher? ForStrings(int number, int generation) => Create(_settings.StringCipher, number, generation);

    internal PdfCipher? ForStream(int number, int generation, PdfDictionary dictionary)
    {
        string? type = dictionary.GetWritten("Type") is PdfName name ? name.Value : null;
        // Cross-reference streams are read before there is a key.
        if (type == "XRef" || (type == "Metadata" && !_settings.IsMetadataEncrypted))
            return null;
        string cipher = type == "EmbeddedFile" ? _settings.FileCipher : _settings.StreamCipher;
        // A stream may name a cipher of its own.
        PdfObject? filter = dictionary.GetWritten("Filter"),
            parameters = dictionary.GetWritten("DecodeParms");
        if (filter is PdfArray { Count: > 0 } filters)
            (filter, parameters) = (filters.Items[0], (parameters as PdfArray)?.Items.FirstOrDefault() ?? parameters);
        if (filter is PdfName { Value: "Crypt" })
            cipher = (parameters as PdfDictionary)?.GetWritten("Name") is PdfName own ? own.Value : "Identity";
        return Create(cipher, number, generation);
    }

    private PdfCipher? Create(string name, int number, int generation)
    {
        PdfCipherKind kind = _settings.GetCipher(name);
        if (kind == PdfCipherKind.None)
            return null;
        if (_key is null || _settings.Revision >= 5)
            return new PdfCipher(kind, _key);

        // ISO 32000-2, algorithm 1: three bytes of the object's number and two of its generation change the key.
        Span<byte> own = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(own, number);
        BinaryPrimitives.WriteInt32LittleEndian(own[3..], generation);
        ReadOnlySpan<byte> salt = kind == PdfCipherKind.Aes ? "sAlT"u8 : [];
        byte[] hash = PasswordCheck.Md5([.. _key, .. own[..5], .. salt]);
        return new PdfCipher(kind, hash[..Math.Min(_key.Length + 5, hash.Length)]);
    }

    // The bytes a password may stand for: PDFDocEncoding in older files, and UTF-8 in newer ones, whose characters are
    // brought to one form first. Programs do not all follow it, so each tries the other's too.
    private static IEnumerable<byte[]> Encode(string password, int revision)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(password);
        if (Ascii.IsValid(password))
            return [utf8];
        byte[] single = PdfDocEncoding.GetBytes(password),
            normal = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
        return revision >= 5 ? [normal, utf8, single] : [single, utf8];
    }
}
