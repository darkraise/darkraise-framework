using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// HEIC phase 6 (acceptance A11): every hevc-jctvc stream, the all-intra access units cut from the JCT-VC HEVC_v1
// conformance bitstreams (nightly, once materialized), decodes access unit by access unit through one decoder. Each
// kept picture equals its decoded picture hash SEI (MD5, CRC or checksum, H.265 D.3.19), whose parsed values must be
// the ones the row records, and the MD5s of its cropped output planes, from HM, unless the picture is not output.
public sealed class HevcConformanceJctvcTests
{
    public static TheoryData<string> Jctvc() => HevcStreams.Ids("hevc-jctvc", _ => true);

    [Theory]
    [MemberData(nameof(Jctvc))]
    public void Every_kept_picture_decodes_to_its_hashes(string id)
    {
        JsonElement row = HevcStreams.Row("hevc-jctvc", id);
        List<List<byte[]>> accessUnits = HevcStreams.AccessUnits(HevcStreams.Split(HevcStreams.Read("hevc-jctvc", row)));
        JsonElement[] pictures = [.. row.GetProperty("pictures").EnumerateArray()];
        Assert.Equal(pictures.Length, accessUnits.Count);

        var decoder = new HevcDecoder();
        for (int i = 0; i < pictures.Length; i++)
        {
            HevcPicture picture = decoder.DecodePicture(
                accessUnits[i].Select(unit => (ReadOnlyMemory<byte>)unit),
                CancellationToken.None
            );
            JsonElement expected = pictures[i];
            if (expected.GetProperty("hash") is { ValueKind: JsonValueKind.Object } hash)
            {
                string type = hash.GetProperty("type").GetString()!;
                string[] recorded = Recorded(hash);
                Assert.Equal(recorded, Sent(picture.Hash ?? throw new InvalidOperationException($"picture {i}: no hash SEI")));
                Assert.Equal(recorded, Computed(picture, type));
            }

            if (expected.GetProperty("output") is { ValueKind: JsonValueKind.Object } output)
                Assert.Equal(
                    HevcConformanceUnfilteredTests.Planes(output),
                    HevcConformanceUnfilteredTests.Hashes(picture, cropped: true)
                );
        }
    }

    private static string[] Recorded(JsonElement hash) =>
        [
            .. new[] { "y", "u", "v" }
                .Where(name => hash.TryGetProperty(name, out _))
                .Select(name => hash.GetProperty(name).ToString()),
        ];

    // The hash SEI's values as the row records them: MD5s in hex, CRCs and checksums as numbers.
    private static string[] Sent(HevcPictureHash hash) =>
        [
            .. hash.Components.Select(bytes =>
                hash.Type == HevcHashType.Md5
                    ? Convert.ToHexStringLower(bytes)
                    : bytes.Aggregate(0L, (value, b) => (value << 8) | b).ToString(CultureInfo.InvariantCulture)
            ),
        ];

    private static string[] Computed(HevcPicture picture, string type)
    {
        if (type == "md5")
            return HevcConformanceUnfilteredTests.Hashes(picture, cropped: false);
        var values = new List<string>();
        for (int c = 0; c < (picture.ChromaFormatIdc == 0 ? 1 : 3); c++)
        {
            int width = c == 0 ? picture.Width : picture.ChromaWidth;
            int height = c == 0 ? picture.Height : picture.ChromaHeight;
            bool wide = (c == 0 ? picture.BitDepthLuma : picture.BitDepthChroma) > 8;
            long value =
                type == "crc" ? Crc(picture.Plane(c), width, height, wide) : Checksum(picture.Plane(c), width, height, wide);
            values.Add(value.ToString(CultureInfo.InvariantCulture));
        }

        return [.. values];
    }

    // D.3.19 (HM's calcCRC): CRC-16 with polynomial 0x1021 over each sample's low byte, then its high byte above 8
    // bits, then 16 zero bits.
    private static long Crc(ushort[] plane, int width, int height, bool wide)
    {
        int crc = 0xFFFF;
        void Bits(int value, int count)
        {
            for (int bit = count - 1; bit >= 0; bit--)
            {
                int msb = (crc >> 15) & 1;
                crc = (((crc << 1) + ((value >> bit) & 1)) & 0xFFFF) ^ (msb * 0x1021);
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int sample = plane[(y * width) + x];
                Bits(sample & 0xFF, 8);
                if (wide)
                    Bits(sample >> 8, 8);
            }
        }

        Bits(0, 16);
        return crc;
    }

    // D.3.19 (HM's calcChecksum): each byte XORed with a mask of its position, summed modulo 2^32.
    private static long Checksum(ushort[] plane, int width, int height, bool wide)
    {
        uint sum = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                uint mask = (uint)((x & 0xFF) ^ (y & 0xFF) ^ (x >> 8) ^ (y >> 8));
                int sample = plane[(y * width) + x];
                sum += (uint)(sample & 0xFF) ^ mask;
                if (wide)
                    sum += (uint)(sample >> 8) ^ mask;
            }
        }

        return sum;
    }
}
