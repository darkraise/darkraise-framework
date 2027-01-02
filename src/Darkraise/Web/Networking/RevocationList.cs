using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Web.Networking;

/// <summary>The certificates that an authority has revoked, as the list it signs says (RFC 5280 §5).</summary>
internal sealed class RevocationList
{
    private const string PlacesId = "2.5.29.31";
    private const string ScopeId = "2.5.29.28";

    private static readonly Asn1Tag First = new(TagClass.ContextSpecific, 0);
    private static readonly Asn1Tag Address = new(TagClass.ContextSpecific, 6);

    // In their order. The last 16 bytes of each, of the 20 that one may have: authorities put at least 8 random bytes into them.
    private readonly UInt128[] _serials;

    private RevocationList(UInt128[] serials, DateTimeOffset ends) => (_serials, Ends) = (serials, ends);

    /// <summary>Gets when the authority has the next list.</summary>
    public DateTimeOffset Ends { get; }

    public int Count => _serials.Length;

    /// <summary>Gets whether the authority has revoked a certificate of its own.</summary>
    /// <param name="serial">The certificate's serial number, its highest byte first.</param>
    public bool Contains(ReadOnlySpan<byte> serial) => Array.BinarySearch(_serials, Short(serial)) >= 0;

    /// <summary>Gets where a certificate says that the list of its authority is; null for nowhere that http leads to.</summary>
    public static ListPlace? PlaceOf(X509Certificate2 certificate)
    {
        if (certificate.Extensions.FirstOrDefault(static one => one.Oid?.Value == PlacesId) is not { } extension)
            return null;
        try
        {
            AsnReader places = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
            while (places.HasData)
            {
                AsnReader place = places.ReadSequence();
                if (!place.HasData || !place.PeekTag().HasSameClassAndValue(First))
                    continue;
                AsnReader name = place.ReadSequence(First);
                // What is left says that the list is another authority's, or has some of the reasons alone.
                if (
                    !place.HasData
                    && AddressesIn(name).Find(static one => one.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        is { } address
                )
                    return new ListPlace(
                        address,
                        certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(static one => one.CertificateAuthority)
                    );
            }
        }
        catch (AsnContentException) { }
        return null;
    }

    /// <summary>Reads a list that came from anywhere.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="issuer">The certificate of the authority whose list it has to be.</param>
    /// <param name="place">What the list is for. An authority may have split it, and signs each part.</param>
    /// <param name="now">The time.</param>
    /// <returns>
    /// The list; null when the authority has not signed it, when it is too old, and when it may mean something else than that
    /// those of the authority's own certificates that name this place are revoked if they are in it, and else are not.
    /// </returns>
    public static RevocationList? Read(ReadOnlyMemory<byte> bytes, X509Certificate2 issuer, ListPlace place, DateTimeOffset now)
    {
        try
        {
            AsnReader whole = new AsnReader(bytes, AsnEncodingRules.DER).ReadSequence();
            ReadOnlyMemory<byte> signed = whole.PeekEncodedValue();
            AsnReader list = whole.ReadSequence();
            ReadOnlyMemory<byte> algorithm = whole.PeekEncodedValue();
            string method = whole.ReadSequence().ReadObjectIdentifier();
            return MaySign(issuer) && IsSigned(signed.Span, method, whole.ReadBitString(out _), issuer)
                ? Read(list, algorithm.Span, issuer, place, now)
                : null;
        }
        catch (Exception e) when (e is AsnContentException or CryptographicException)
        {
            return null;
        }
    }

    private static RevocationList? Read(
        AsnReader list,
        ReadOnlySpan<byte> algorithm,
        X509Certificate2 issuer,
        ListPlace place,
        DateTimeOffset now
    )
    {
        if (list.PeekTag().HasSameClassAndValue(Asn1Tag.Integer))
            list.ReadInteger();
        if (
            !list.ReadEncodedValue().Span.SequenceEqual(algorithm)
            || !list.ReadEncodedValue().Span.SequenceEqual(issuer.SubjectName.RawData)
        )
            return null;
        ReadTime(list);
        if (!list.HasData || list.PeekTag() is not { TagClass: TagClass.Universal, TagValue: 23 or 24 })
            return null;
        DateTimeOffset ends = ReadTime(list);
        if (ends <= now)
            return null;
        var serials = new List<UInt128>();
        if (list.HasData && list.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence))
        {
            AsnReader entries = list.ReadSequence();
            while (entries.HasData)
            {
                AsnReader entry = entries.ReadSequence();
                serials.Add(Short(entry.ReadIntegerBytes().Span));
                entry.ReadEncodedValue();
                if (entry.HasData && !IsUnderstood(entry.ReadSequence(), place))
                    return null;
            }
        }
        if (list.HasData && !IsUnderstood(list.ReadSequence(First).ReadSequence(), place))
            return null;
        serials.Sort();
        return new RevocationList([.. serials], ends);
    }

    // What must be understood is not, but for the scope of a list: one of changes alone is such a case.
    private static bool IsUnderstood(AsnReader extensions, ListPlace place)
    {
        while (extensions.HasData)
        {
            AsnReader extension = extensions.ReadSequence();
            string id = extension.ReadObjectIdentifier();
            bool isCritical = extension.PeekTag().HasSameClassAndValue(Asn1Tag.Boolean) && extension.ReadBoolean();
            if (id == ScopeId ? !Covers(extension.ReadOctetString(), place) : isCritical)
                return false;
        }
        return true;
    }

    // RFC 5280 §6.3.3 (b)(2).
    private static bool Covers(byte[] extension, ListPlace place)
    {
        AsnReader scope = new AsnReader(extension, AsnEncodingRules.DER).ReadSequence();
        while (scope.HasData)
        {
            Asn1Tag tag = scope.PeekTag();
            if (tag.TagClass != TagClass.ContextSpecific)
                return false;
            bool isCovered = tag.TagValue switch
            {
                0 => AddressesIn(scope.ReadSequence(First)).Contains(place.Address),
                // For servers alone, and for authorities alone.
                1 => !scope.ReadBoolean(tag) || !place.IsOfAuthority,
                2 => !scope.ReadBoolean(tag) || place.IsOfAuthority,
                // With the certificates of other authorities, and for attributes alone.
                4 or 5 => !scope.ReadBoolean(tag),
                // For some of the reasons alone.
                _ => false,
            };
            if (!isCovered)
                return false;
        }
        return true;
    }

    private static List<string> AddressesIn(AsnReader point)
    {
        var addresses = new List<string>();
        if (!point.PeekTag().HasSameClassAndValue(First))
            return addresses;
        AsnReader names = point.ReadSequence(First);
        while (names.HasData)
            if (names.PeekTag().HasSameClassAndValue(Address))
                addresses.Add(names.ReadCharacterString(UniversalTagNumber.IA5String, Address));
            else
                names.ReadEncodedValue();
        return addresses;
    }

    private static bool MaySign(X509Certificate2 issuer) =>
        issuer.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault()?.KeyUsages.HasFlag(X509KeyUsageFlags.CrlSign) != false;

    private static bool IsSigned(ReadOnlySpan<byte> signed, string method, byte[] signature, X509Certificate2 issuer)
    {
        HashAlgorithmName? hash = method switch
        {
            "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
            "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
            "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
            _ => null,
        };
        if (hash is not { } known)
            return false;
        if (method.StartsWith("1.2.840.10045", StringComparison.Ordinal))
        {
            using ECDsa? curve = issuer.GetECDsaPublicKey();
            return curve?.VerifyData(signed, signature, known, DSASignatureFormat.Rfc3279DerSequence) == true;
        }
        using RSA? key = issuer.GetRSAPublicKey();
        return key?.VerifyData(signed, signature, known, RSASignaturePadding.Pkcs1) == true;
    }

    private static DateTimeOffset ReadTime(AsnReader reader) =>
        reader.PeekTag().HasSameClassAndValue(Asn1Tag.UtcTime) ? reader.ReadUtcTime(2049) : reader.ReadGeneralizedTime();

    private static UInt128 Short(ReadOnlySpan<byte> serial)
    {
        UInt128 number = 0;
        foreach (byte one in serial)
            number = number << 8 | one;
        return number;
    }
}

/// <summary>Where a certificate says that the list of its authority is.</summary>
/// <param name="Address">The http address.</param>
/// <param name="IsOfAuthority">Whether the certificate is one of an authority, which may have a list of their own.</param>
internal readonly record struct ListPlace(string Address, bool IsOfAuthority);
