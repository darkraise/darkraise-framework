using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// HEIC phase 4b: every conformance/hevc stream of the unfiltered group (deblocking and SAO off) decodes to the MD5s of
// its decoded picture hash SEI, over the whole coded picture with samples of up to 8 bits as one byte (H.265 D.3.19),
// and to the MD5s of its output planes, cropped to the conformance window as 16-bit little-endian samples.
public sealed class HevcConformanceUnfilteredTests
{
    public static TheoryData<string> Unfiltered() =>
        HevcStreams.Ids("hevc", row => row.GetProperty("group").GetString() == "unfiltered");

    [Theory]
    [MemberData(nameof(Unfiltered))]
    public void The_picture_decodes_to_its_hashes(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        JsonElement expected = row.GetProperty("pictures")[0];
        HevcPicture picture = Decode(row);

        JsonElement hash = expected.GetProperty("hash");
        Assert.Equal("md5", hash.GetProperty("type").GetString());
        Assert.Equal(Planes(hash), Hashes(picture, cropped: false));
        Assert.Equal(Planes(expected.GetProperty("output")), Hashes(picture, cropped: true));
    }

    internal static HevcPicture Decode(JsonElement row) =>
        new HevcDecoder().DecodePicture(
            HevcStreams.Split(HevcStreams.Read("hevc", row)).Select(unit => (ReadOnlyMemory<byte>)unit),
            CancellationToken.None
        );

    internal static string[] Planes(JsonElement hashes) =>
        [
            .. new[] { "y", "u", "v" }
                .Where(name => hashes.TryGetProperty(name, out _))
                .Select(name => hashes.GetProperty(name).GetString()!),
        ];

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The decoded picture hash SEI and the corpus's output references are MD5s."
    )]
    internal static string[] Hashes(HevcPicture picture, bool cropped)
    {
        var hashes = new List<string>();
        for (int c = 0; c < (picture.ChromaFormatIdc == 0 ? 1 : 3); c++)
        {
            int scale = c == 0 ? 1 : 2;
            int width = c == 0 ? picture.Width : picture.ChromaWidth;
            int height = c == 0 ? picture.Height : picture.ChromaHeight;
            int depth = c == 0 ? picture.BitDepthLuma : picture.BitDepthChroma;
            int left = cropped ? picture.CropLeft / scale : 0;
            int top = cropped ? picture.CropTop / scale : 0;
            int right = cropped ? width - (picture.CropRight / scale) : width;
            int bottom = cropped ? height - (picture.CropBottom / scale) : height;
            bool wide = cropped || depth > 8;
            var bytes = new List<byte>();
            ushort[] plane = picture.Plane(c);
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    ushort sample = plane[(y * width) + x];
                    bytes.Add((byte)sample);
                    if (wide)
                        bytes.Add((byte)(sample >> 8));
                }
            }

            hashes.Add(Convert.ToHexStringLower(MD5.HashData(bytes.ToArray())));
        }

        return [.. hashes];
    }
}
