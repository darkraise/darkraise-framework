// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jcmarker.c and src/jcicc.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.Jpeg;

// jcmarker.c's emitters for the markers libjpeg writes in a Huffman file: SOI, the JFIF APP0 jpeg_set_defaults asks
// for (version 1.01, no density unit, density 1x1, no thumbnail), DQT, SOF, DHT, SOS and EOI; and the metadata
// segments an application adds with jpeg_write_marker and jcicc.c's jpeg_write_icc_profile (spec §5).
internal sealed class JpegMarkerWriter(IBufferWriter<byte> output)
{
    public const byte Soi = 0xD8;
    public const byte Eoi = 0xD9;
    public const byte Sof0 = 0xC0;
    public const byte Sof1 = 0xC1;
    public const byte Sof2 = 0xC2;
    private const byte Dht = 0xC4;
    private const byte Sos = 0xDA;
    private const byte Dqt = 0xDB;
    private const byte App0 = 0xE0;
    private const byte App1 = 0xE1;
    private const byte App2 = 0xE2;
    private const byte App13 = 0xED;
    private const int MaxIccChunk = 65_519;

    private static ReadOnlySpan<byte> ExifPrefix => "Exif\0\0"u8;
    private static ReadOnlySpan<byte> XmpPrefix => "http://ns.adobe.com/xap/1.0/\0"u8;
    private static ReadOnlySpan<byte> IccPrefix => "ICC_PROFILE\0"u8;

    // "Photoshop 3.0\0", then one image resource: "8BIM", id 0x0404 (IPTC-NAA) and an empty Pascal name.
    private static ReadOnlySpan<byte> IptcPrefix => "Photoshop 3.0\0"u8 + "8BIM"u8 + "\u0004\u0004\0\0"u8;

    private readonly IBufferWriter<byte> _output = output ?? throw new ArgumentNullException(nameof(output));

    public void WriteSoi() => WriteMarker(Soi);

    public void WriteEoi() => WriteMarker(Eoi);

    public void WriteJfifApp0()
    {
        WriteMarker(App0);
        Write2(16);
        Write([(byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0]);
        Write2(1);
        Write2(1);
        Write([0, 0]);
    }

    public void WriteExif(ReadOnlySpan<byte> exif)
    {
        WriteSegmentHeader(App1, ExifPrefix.Length + exif.Length);
        Write(ExifPrefix);
        Write(exif);
    }

    public void WriteXmp(ReadOnlySpan<byte> xmp)
    {
        WriteSegmentHeader(App1, XmpPrefix.Length + xmp.Length);
        Write(XmpPrefix);
        Write(xmp);
    }

    // jpeg_write_icc_profile: chunks of at most 65,519 bytes, each numbered from 1 with the chunk count.
    public void WriteIccProfile(ReadOnlySpan<byte> profile)
    {
        int chunks = (profile.Length + MaxIccChunk - 1) / MaxIccChunk;
        for (int chunk = 1; !profile.IsEmpty; chunk++)
        {
            int length = Math.Min(profile.Length, MaxIccChunk);
            WriteSegmentHeader(App2, IccPrefix.Length + 2 + length);
            Write(IccPrefix);
            WriteByte((byte)chunk);
            WriteByte((byte)chunks);
            Write(profile[..length]);
            profile = profile[length..];
        }
    }

    // The resource's 4-byte big-endian data length, the datasets, and a zero byte that pads odd data to even.
    public void WriteIptc(ReadOnlySpan<byte> datasets)
    {
        int pad = datasets.Length & 1;
        WriteSegmentHeader(App13, IptcPrefix.Length + 4 + datasets.Length + pad);
        Write(IptcPrefix);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)datasets.Length);
        Write(length);
        Write(datasets);
        if (pad != 0)
            WriteByte(0);
    }

    // quantValues is in natural order; DQT carries it in zigzag order, 16-bit when any value exceeds 255.
    public void WriteDqt(int index, ReadOnlySpan<ushort> quantValues)
    {
        bool wide = false;
        for (int i = 0; i < 64; i++)
            wide |= quantValues[i] > 255;
        WriteMarker(Dqt);
        Write2(wide ? (64 * 2) + 3 : 64 + 3);
        WriteByte((byte)(index + (wide ? 0x10 : 0)));
        ReadOnlySpan<byte> naturalOrder = HuffmanScanDecoder.NaturalOrder;
        for (int i = 0; i < 64; i++)
        {
            ushort value = quantValues[naturalOrder[i]];
            if (wide)
                WriteByte((byte)(value >> 8));
            WriteByte((byte)value);
        }
    }

    public void WriteSof(byte marker, int width, int height, ReadOnlySpan<JpegEncodeComponent> components)
    {
        WriteMarker(marker);
        Write2((3 * components.Length) + 8);
        WriteByte(8);
        Write2(height);
        Write2(width);
        WriteByte((byte)components.Length);
        foreach (var component in components)
        {
            WriteByte((byte)component.Id);
            WriteByte((byte)((component.H << 4) + component.V));
            WriteByte((byte)component.QuantTable);
        }
    }

    public void WriteDht(int index, bool ac, JpegHuffmanTable table)
    {
        int length = 0;
        for (int i = 1; i <= 16; i++)
            length += table.Bits[i];
        WriteMarker(Dht);
        Write2(length + 2 + 1 + 16);
        WriteByte((byte)(index + (ac ? 0x10 : 0)));
        Write(table.Bits.AsSpan(1, 16));
        Write(table.Values.AsSpan(0, length));
    }

    // td is 0 for a DC refinement scan and ta 0 for a scan without AC coefficients, as emit_sos writes them.
    public void WriteSos(ReadOnlySpan<JpegEncodeComponent> components, int ss, int se, int ah, int al)
    {
        WriteMarker(Sos);
        Write2((2 * components.Length) + 6);
        WriteByte((byte)components.Length);
        foreach (var component in components)
        {
            int td = ss == 0 && ah == 0 ? component.DcTable : 0;
            int ta = se != 0 ? component.AcTable : 0;
            WriteByte((byte)component.Id);
            WriteByte((byte)((td << 4) + ta));
        }
        WriteByte((byte)ss);
        WriteByte((byte)se);
        WriteByte((byte)((ah << 4) + al));
    }

    private void WriteMarker(byte marker) => Write([0xFF, marker]);

    private void WriteSegmentHeader(byte marker, int payloadLength)
    {
        if (payloadLength > ushort.MaxValue - 2)
            throw new InvalidOperationException($"A marker segment holds at most 65,533 bytes, not {payloadLength}.");
        WriteMarker(marker);
        Write2(payloadLength + 2);
    }

    private void Write2(int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        Write(bytes);
    }

    private void WriteByte(byte value) => Write([value]);

    private void Write(ReadOnlySpan<byte> bytes) => _output.Write(bytes);
}
