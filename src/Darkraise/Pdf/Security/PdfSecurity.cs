using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Writing;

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

    /// <summary>Makes the key of a new file (ISO 32000-2, 7.6.4.4), whose data is encrypted with 256 bits of AES.</summary>
    /// <param name="wanted">The passwords and permissions.</param>
    /// <param name="dictionary">What the file keeps of them.</param>
    internal static PdfSecurity Create(PdfEncryption wanted, out PdfDictionary dictionary)
    {
        const int Revision = 6;
        const int ReservedBits = unchecked((int)0xFFFFF0C0);
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] user = GetPassword(wanted.UserPassword),
            // An empty one would let everyone do everything.
            owner = string.IsNullOrEmpty(wanted.OwnerPassword)
                ? RandomNumberGenerator.GetBytes(32)
                : GetPassword(wanted.OwnerPassword);
        (byte[] userHash, byte[] userKey) = Lock(user, []);
        (byte[] ownerHash, byte[] ownerKey) = Lock(owner, userHash);
        int permissions = (int)(wanted.Permissions & PdfPermissions.All) | ReservedBits;

        // The permissions again, so that a reader sees whether someone changed them.
        byte[] check = new byte[16];
        RandomNumberGenerator.Fill(check.AsSpan(12));
        BinaryPrimitives.WriteInt32LittleEndian(check, permissions);
        BinaryPrimitives.WriteInt32LittleEndian(check.AsSpan(4), -1);
        "Tadb"u8.CopyTo(check.AsSpan(8));
        using Aes aes = Aes.Create();
        aes.Key = key;
        dictionary = Values.Dictionary(
            ("Filter", Values.Name("Standard")),
            ("V", Values.Integer(5)),
            ("R", Values.Integer(Revision)),
            ("Length", Values.Integer(256)),
            ("P", Values.Integer(permissions)),
            ("U", new PdfString(userHash, true)),
            ("UE", new PdfString(userKey, true)),
            ("O", new PdfString(ownerHash, true)),
            ("OE", new PdfString(ownerKey, true)),
            ("Perms", new PdfString(aes.EncryptEcb(check, PaddingMode.None), true)),
            (
                "CF",
                Values.Dictionary(
                    (
                        "StdCF",
                        Values.Dictionary(
                            ("CFM", Values.Name("AESV3")),
                            ("AuthEvent", Values.Name("DocOpen")),
                            ("Length", Values.Integer(32))
                        )
                    )
                )
            ),
            ("StmF", Values.Name("StdCF")),
            ("StrF", Values.Name("StdCF"))
        );
        return new PdfSecurity(EncryptionSettings.Read(dictionary, []), key, true);

        static byte[] GetPassword(string text)
        {
            const int Longest = 127;
            byte[] bytes = Encoding.UTF8.GetBytes(text.Normalize(NormalizationForm.FormKC));
            return bytes[..Math.Min(bytes.Length, Longest)];
        }

        // A hash that a password is known by, and the key encrypted with another hash of it.
        (byte[] Hash, byte[] Key) Lock(byte[] password, byte[] added)
        {
            byte[] salts = RandomNumberGenerator.GetBytes(16);
            byte[] hash = PasswordCheck.Hash(Revision, password, salts.AsSpan(0, 8), added);
            using Aes locked = Aes.Create();
            locked.Key = PasswordCheck.Hash(Revision, password, salts.AsSpan(8), added);
            return ([.. hash, .. salts], locked.EncryptCbc(key, new byte[16], PaddingMode.None));
        }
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
