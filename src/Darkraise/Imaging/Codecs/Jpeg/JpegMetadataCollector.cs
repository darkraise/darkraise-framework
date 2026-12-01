// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdmarker.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Globalization;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jpeg;

/// <summary>The metadata blocks a JPEG carries, as the codec keeps them.</summary>
internal sealed class JpegMetadata
{
    /// <summary>The first EXIF APP1's TIFF bytes, without the <c>Exif\0\0</c> prefix.</summary>
    public byte[]? Exif { get; init; }

    /// <summary>The first standard XMP APP1's packet, without its namespace prefix.</summary>
    public byte[]? Xmp { get; init; }

    /// <summary>The ICC profile assembled from a complete set of APP2 chunks.</summary>
    public byte[]? IccProfile { get; init; }

    /// <summary>The data of the first IPTC resource (0x0404) in the concatenated APP13 <c>Photoshop 3.0</c> segments.</summary>
    public byte[]? Iptc { get; init; }

    /// <summary>EXIF IFD0 tag 0x0112 when it holds 1 to 8; otherwise 1.</summary>
    public int Orientation { get; init; } = 1;
}

/// <summary>The JFIF APP0 fields <c>examine_app0</c> keeps.</summary>
internal sealed record JfifInfo(int MajorVersion, int MinorVersion, int DensityUnit, int XDensity, int YDensity);

/// <summary>The Adobe APP14 fields <c>examine_app14</c> reads.</summary>
internal sealed record AdobeInfo(int Version, int Flags0, int Flags1, int Transform);

/// <summary>The kinds of APPn body the collector keeps.</summary>
internal enum JpegMetadataBlock
{
    None,
    Exif,
    Xmp,
    Icc,
    Photoshop,
}

/// <summary>
/// Receives the APPn segments the marker reader meets and keeps the blocks the codec reports. JFIF and Adobe follow
/// <c>examine_app0</c> and <c>examine_app14</c> (the last one read wins); ICC assembly follows <c>jdicc.c</c>
/// <c>jpeg_read_icc_profile</c>. Each kept block is charged to <see cref="DecodeLimits.MaxMetadataBytes"/> before it is
/// read, so an over-limit block is refused before any buffer of its size exists.
/// </summary>
internal sealed class JpegMetadataCollector(DecodeLimits limits)
{
    /// <summary>The bytes of a body the reader shows <see cref="Charge"/> and the examine methods: the longest signature.</summary>
    public const int PrefixLength = 29;

    private const int App0DataLength = 14;
    private const int App14DataLength = 12;
    private const int IccOverhead = 14;
    private const int IptcResource = 0x0404;

    private static ReadOnlySpan<byte> ExifSignature => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> XmpSignature => "http://ns.adobe.com/xap/1.0/\0"u8;
    private static ReadOnlySpan<byte> IccSignature => "ICC_PROFILE\0"u8;
    private static ReadOnlySpan<byte> PhotoshopSignature => "Photoshop 3.0\0"u8;
    private static ReadOnlySpan<byte> ResourceSignature => "8BIM"u8;

    private readonly List<(int Sequence, int Count, byte[] Data)> _icc = [];
    private readonly List<byte[]> _photoshop = [];
    private long _charged;
    private byte[]? _exif;
    private byte[]? _xmp;

    /// <summary>The last JFIF APP0 read, or null.</summary>
    public JfifInfo? Jfif { get; private set; }

    /// <summary>The last Adobe APP14 read, or null.</summary>
    public AdobeInfo? Adobe { get; private set; }

    /// <summary><c>examine_app0</c>: an APP0 of at least 14 bytes starting <c>JFIF\0</c>.</summary>
    public void ExamineApp0(ReadOnlySpan<byte> data)
    {
        if (data.Length >= App0DataLength && data.StartsWith("JFIF\0"u8))
            Jfif = new JfifInfo(data[5], data[6], data[7], (data[8] << 8) + data[9], (data[10] << 8) + data[11]);
    }

    /// <summary><c>examine_app14</c>: an APP14 of at least 12 bytes starting <c>Adobe</c>.</summary>
    public void ExamineApp14(ReadOnlySpan<byte> data)
    {
        if (data.Length >= App14DataLength && data.StartsWith("Adobe"u8))
            Adobe = new AdobeInfo((data[5] << 8) + data[6], (data[7] << 8) + data[8], (data[9] << 8) + data[10], data[11]);
    }

    /// <summary>
    /// Decides from the start of an APP1, APP2 or APP13 body whether the codec keeps it, and when it does, charges the
    /// bytes it keeps to the metadata limit.
    /// </summary>
    /// <param name="marker">The segment's marker.</param>
    /// <param name="prefix">Up to <see cref="PrefixLength"/> bytes of the body.</param>
    /// <param name="length">The body's whole length.</param>
    /// <exception cref="ImageLimitExceededException">The kept metadata would pass the limit.</exception>
    public JpegMetadataBlock Charge(int marker, ReadOnlySpan<byte> prefix, int length)
    {
        (JpegMetadataBlock block, int overhead) = marker switch
        {
            0xE1 when _exif is null && prefix.StartsWith(ExifSignature) => (JpegMetadataBlock.Exif, ExifSignature.Length),
            0xE1 when _xmp is null && prefix.StartsWith(XmpSignature) => (JpegMetadataBlock.Xmp, XmpSignature.Length),
            0xE2 when length >= IccOverhead && prefix.StartsWith(IccSignature) => (JpegMetadataBlock.Icc, IccOverhead),
            0xED when prefix.StartsWith(PhotoshopSignature) => (JpegMetadataBlock.Photoshop, PhotoshopSignature.Length),
            _ => (JpegMetadataBlock.None, 0),
        };
        if (block == JpegMetadataBlock.None)
            return block;
        long kept = length - overhead;
        if (_charged + kept > limits.MaxMetadataBytes)
            throw new ImageLimitExceededException(
                $"The file holds more than {limits.MaxMetadataBytes.ToString(CultureInfo.InvariantCulture)} bytes of metadata; "
                    + $"the limit is {limits.MaxMetadataBytes.ToString(CultureInfo.InvariantCulture)}."
            );
        _charged += kept;
        return block;
    }

    /// <summary>Keeps a whole body that <see cref="Charge"/> accepted as <paramref name="block"/>.</summary>
    public void Keep(JpegMetadataBlock block, ReadOnlySpan<byte> body)
    {
        switch (block)
        {
            case JpegMetadataBlock.Exif:
                _exif = Copy(body[ExifSignature.Length..]);
                break;
            case JpegMetadataBlock.Xmp:
                _xmp = Copy(body[XmpSignature.Length..]);
                break;
            case JpegMetadataBlock.Icc:
                _icc.Add((body[12], body[13], Copy(body[IccOverhead..])));
                break;
            case JpegMetadataBlock.Photoshop:
                _photoshop.Add(Copy(body[PhotoshopSignature.Length..]));
                break;
        }
    }

    /// <summary>The blocks kept so far: the ICC profile assembled, the IPTC resource found and the orientation read.</summary>
    public JpegMetadata Build() =>
        new()
        {
            Exif = _exif,
            Xmp = _xmp,
            IccProfile = AssembleIcc(),
            Iptc = FindIptc(),
            Orientation = _exif is null ? 1 : ReadOrientation(_exif),
        };

    // jpeg_read_icc_profile: one count for every chunk, sequence numbers 1..count each present once, some data.
    private byte[]? AssembleIcc()
    {
        if (_icc.Count == 0)
            return null;
        int count = _icc[0].Count;
        var bySequence = new byte[]?[count + 1];
        foreach (var (sequence, chunkCount, data) in _icc)
        {
            if (chunkCount != count || sequence <= 0 || sequence > count || bySequence[sequence] is not null)
                return null;
            bySequence[sequence] = data;
        }
        long total = 0;
        for (int i = 1; i <= count; i++)
        {
            if (bySequence[i] is not { } chunk)
                return null;
            total += chunk.Length;
        }
        if (total == 0)
            return null;
        byte[] profile = AllocationHook.Allocate<byte>(total);
        int at = 0;
        for (int i = 1; i <= count; i++)
        {
            bySequence[i]!.CopyTo(profile, at);
            at += bySequence[i]!.Length;
        }
        return profile;
    }

    // The image resources of the concatenated APP13 bodies: "8BIM", a 2-byte id, a Pascal name padded to an even
    // length, a 4-byte size and the data padded to an even length. A resource that does not fit ends the walk.
    private byte[]? FindIptc()
    {
        if (_photoshop.Count == 0)
            return null;
        byte[] all = _photoshop[0];
        if (_photoshop.Count > 1)
        {
            all = AllocationHook.Allocate<byte>(_photoshop.Sum(b => (long)b.Length));
            int offset = 0;
            foreach (byte[] body in _photoshop)
            {
                body.CopyTo(all, offset);
                offset += body.Length;
            }
        }
        int at = 0;
        while (all.Length - at >= 12 && all.AsSpan(at).StartsWith(ResourceSignature))
        {
            int id = BinaryPrimitives.ReadUInt16BigEndian(all.AsSpan(at + 4));
            int name = 1 + all[at + 6];
            int sizeAt = at + 6 + name + (name & 1);
            if (all.Length - sizeAt < 4)
                return null;
            long size = BinaryPrimitives.ReadUInt32BigEndian(all.AsSpan(sizeAt));
            int dataAt = sizeAt + 4;
            if (size > all.Length - dataAt)
                return null;
            if (id == IptcResource)
                return Copy(all.AsSpan(dataAt, (int)size));
            at = dataAt + (int)size + (int)(size & 1);
        }
        return null;
    }

    // IFD0 tag 0x0112, a SHORT. Any read outside the block or a value outside 1-8 gives 1.
    private static int ReadOrientation(byte[] tiff)
    {
        if (tiff.Length < 8)
            return 1;
        bool little;
        if (tiff[0] == 0x49 && tiff[1] == 0x49)
            little = true;
        else if (tiff[0] == 0x4D && tiff[1] == 0x4D)
            little = false;
        else
            return 1;
        uint U16(int at) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(at))
                : BinaryPrimitives.ReadUInt16BigEndian(tiff.AsSpan(at));
        uint U32(int at) =>
            little
                ? BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(at))
                : BinaryPrimitives.ReadUInt32BigEndian(tiff.AsSpan(at));
        if (U16(2) != 42)
            return 1;
        long ifd = U32(4);
        if (ifd > tiff.Length - 2)
            return 1;
        long entries = U16((int)ifd);
        for (long i = 0; i < entries; i++)
        {
            long entry = ifd + 2 + (i * 12);
            if (entry > tiff.Length - 12)
                return 1;
            if (U16((int)entry) != 0x0112)
                continue;
            if (U16((int)entry + 2) != 3 || U32((int)entry + 4) < 1)
                return 1;
            uint value = U16((int)entry + 8);
            return value is >= 1 and <= 8 ? (int)value : 1;
        }
        return 1;
    }

    private static byte[] Copy(ReadOnlySpan<byte> data)
    {
        byte[] copy = AllocationHook.Allocate<byte>(data.Length);
        data.CopyTo(copy);
        return copy;
    }
}
