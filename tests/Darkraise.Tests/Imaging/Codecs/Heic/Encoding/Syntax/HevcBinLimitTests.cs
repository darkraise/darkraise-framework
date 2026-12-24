using System.Security.Cryptography;
using Darkraise.Imaging.Codecs.Heic.Hevc;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Sao;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

// 7.4.3.10: a picture has at most 32 bins for every three bytes of its slice beside those its size allows, and
// cabac_zero_words lengthen a slice that would have more.
public class HevcBinLimitTests
{
    // The 8-point matrix of 8.6.4.2, whose rows are the DCT's times 64 * sqrt(8).
    private static readonly int[][] s_matrix =
    [
        [64, 64, 64, 64, 64, 64, 64, 64],
        [89, 75, 50, 18, -18, -50, -75, -89],
        [83, 36, -36, -83, -83, -36, 36, 83],
        [75, -18, -89, -50, 50, 89, 18, -75],
        [64, -64, -64, 64, 64, -64, -64, 64],
        [50, -89, 18, 75, -75, -18, 89, -50],
        [36, -83, 83, -36, -36, 83, -83, 36],
        [18, -50, 75, -89, 89, -75, 50, -18],
    ];

    // allowed is what a coded picture of 64x64 may have for its size: 64 * 64 samples of 12, 15, 16 and 20 bits, over 32.
    // The width is rounded up to a multiple of eight.
    [Theory]
    [InlineData(64, 8, true, 1536)]
    [InlineData(58, 8, true, 1536)]
    [InlineData(64, 10, true, 1920)]
    [InlineData(64, 8, false, 2048)]
    [InlineData(64, 10, false, 2560)]
    public void Every_kind_of_bin_counts_against_the_limit(int width, int depth, bool hasChroma, int allowed)
    {
        ushort[]? chroma = hasChroma ? new ushort[width / 2 * 32] : null;
        HevcEncoderInput input = HevcEncoderInput.Whole(width, 64, new ushort[width * 64], chroma, chroma);
        var output = new HevcBitWriter();
        HevcParameterSets.WriteSliceHeader(output, input, new HevcEncoderSettings(depth, 26, HevcSearchEffort.Fast));
        var writer = new HevcCabacWriter(output, new byte[HevcContexts.Count]);
        for (int i = 0; i < 9000; i++)
            writer.Bin(0, 0);
        for (int i = 0; i < 40; i++)
        {
            writer.Terminate(0);
            writer.Bypass(0x15, 5);
        }

        writer.Terminate(1);
        writer.Finish();
        int length = output.ToNalUnit(19).Length;

        // The shortest unit in whole zero words that 9,241 bins fit.
        int least = ((3 * (9241 - allowed)) + 31) / 32;
        Assert.InRange(length, least, least + 2);
    }

    // The slices Kvazaar 2.3.1 writes for the pictures hold 13,423 and 18,972 bins in 894 and 1,585 bytes, where 11,584 and
    // 18,443 are allowed. The rest is theirs byte for byte.
    [Theory]
    [InlineData(false, 22, 161, 894, "45871e9f81007ab5686cce4aeec5dad81158f04e8e9a89f2e886e973497104b1", 58)]
    [InlineData(true, 30, 384, 1585, "6829705242e07bba009efef2caca32f02d660f69a351bb6ea445ef74679722c7", 17)]
    public void A_slice_past_the_limit_is_Kvazaars_and_zero_words(
        bool hasChroma,
        int qp,
        int amplitude,
        int length,
        string hash,
        int words
    )
    {
        var random = new Random(1);
        HevcEncoderInput input = HevcEncoderInput.Whole(
            64,
            64,
            Signs(random, 64, amplitude),
            hasChroma ? Signs(random, 32, amplitude) : null,
            hasChroma ? Signs(random, 32, amplitude) : null
        );
        HevcEncoderPicture? finished = null;
        HevcEncodedPicture picture = HevcPictureEncoder.Encode(
            input,
            new HevcEncoderSettings(8, qp, HevcSearchEffort.Slow),
            TestContext.Current.CancellationToken,
            p => finished = p
        );

        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(picture.Slice.AsSpan(0, length))));
        Assert.Equal(string.Concat(Enumerable.Repeat("000003", words)), Convert.ToHexString(picture.Slice.AsSpan(length)));

        HevcPicture decoded = new HevcDecoder().DecodePicture(
            [picture.Vps, picture.Sps, picture.Pps, picture.Slice],
            TestContext.Current.CancellationToken
        );
        ushort[][] planes = hasChroma ? [decoded.Y, decoded.Cb!, decoded.Cr!] : [decoded.Y];
        Assert.Equal(HevcSaoReplay.Reconstruct(finished!).Select(plane => plane.Samples), planes);
    }

    // A square of 8x8 blocks whose coefficients but the DC all have one size, amplitude sixteenths of a sample, and random
    // signs. Near the quantiser's step they cost many bins of little information.
    private static ushort[] Signs(Random random, int side, int amplitude)
    {
        ushort[] plane = new ushort[side * side];
        int[] signs = new int[64];
        for (int block = 0; block < plane.Length / 64; block++)
        {
            for (int i = 1; i < 64; i++)
                signs[i] = (2 * random.Next(2)) - 1;
            (int top, int left) = Math.DivRem(block, side / 8);
            for (int i = 0; i < 64; i++)
            {
                (int y, int x) = Math.DivRem(i, 8);
                int sum = 0;
                for (int k = 1; k < 64; k++)
                    sum += signs[k] * s_matrix[k >> 3][y] * s_matrix[k & 7][x];
                int sample = 128 + (int)((((long)sum * amplitude) + (1 << 18)) >> 19);
                plane[(((top * 8) + y) * side) + (left * 8) + x] = (ushort)Math.Clamp(sample, 0, 255);
            }
        }

        return plane;
    }
}
