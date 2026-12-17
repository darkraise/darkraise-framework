using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class RangeEncoderTests
{
    // python3 tools/conformance/av1_cdf_tables.py --digest, from libaom 3.14.1.
    private const string LibaomDefaultCdfs = "c7c7d7b23a6d6d8284dc683a87d15a9943807ddf4042e27ea9658e0e5ce53f7f";

    // One base_qindex in each coefficient q context, in order.
    private static readonly int[] s_qContextIndexes = [0, 21, 61, 121];

    public static TheoryData<int> EntencCases => Av1Vectors.Indexes("entenc");

    [Theory]
    [MemberData(nameof(EntencCases))]
    public void Matches_libaom_symbol_streams(int index)
    {
        JsonElement vector = Av1Vectors.Load("entenc")[index];
        JsonElement input = vector.GetProperty("in");
        ushort[][] cdfs = Cdfs(input.GetProperty("cdfs"));
        var encoder = new RangeEncoder { AllowUpdateCdf = input.GetProperty("adapt").GetInt32() == 1 };
        foreach (JsonElement op in input.GetProperty("ops").EnumerateArray())
        {
            int[] o = [.. op.EnumerateArray().Select(v => v.GetInt32())];
            switch (o[0])
            {
                case 0:
                    encoder.WriteSymbol(o[2], cdfs[o[1]], cdfs[o[1]].Length - 1);
                    break;
                case 1:
                    encoder.WriteBool(o[1] != 0, 128);
                    break;
                default:
                    encoder.WriteLiteral((uint)o[1], o[2]);
                    break;
            }
        }

        Assert.Equal(vector.GetProperty("out").GetString(), Convert.ToHexStringLower(encoder.Finish()));
        ushort[][] expected = Cdfs(vector.GetProperty("cdfs"));
        Assert.Equal(expected.Length, cdfs.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], cdfs[i]);
    }

    [Fact]
    public void Default_cdfs_match_libaom()
    {
        Assert.True(BitConverter.IsLittleEndian);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (int q in s_qContextIndexes)
            hash.AppendData(MemoryMarshal.AsBytes(DefaultCdfs.Create(q).Words.AsSpan()));
        Assert.Equal(LibaomDefaultCdfs, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(20, 0)]
    [InlineData(21, 1)]
    [InlineData(60, 1)]
    [InlineData(61, 2)]
    [InlineData(120, 2)]
    [InlineData(121, 3)]
    [InlineData(255, 3)]
    public void Coefficient_cdfs_follow_the_q_context(int baseQIndex, int qContext)
    {
        Assert.Equal(qContext, DefaultCdfs.QContext(baseQIndex));
        Assert.Equal(
            DefaultCdfs.Create(s_qContextIndexes[qContext]).TxbSkipCdf(0, 0).ToArray(),
            DefaultCdfs.Create(baseQIndex).TxbSkipCdf(0, 0).ToArray()
        );
    }

    [Fact]
    public void Accessors_read_libaom_layout_and_each_context_is_a_fresh_copy()
    {
        FrameContext context = DefaultCdfs.Create(0);
        // default_partition_cdf[0] is AOM_CDF4(19132, 25510, 30392) in a CDF_SIZE(EXT_PARTITION_TYPES) slot.
        Assert.Equal(
            new ushort[] { 32768 - 19132, 32768 - 25510, 32768 - 30392, 0, 0, 0, 0, 0, 0, 0, 0 },
            context.PartitionCdf(0).ToArray()
        );
        // default_kf_y_mode_cdf[0][0] opens with AOM_CDF13(15588, ...).
        Assert.Equal(32768 - 15588, context.KfYCdf(0, 0)[0]);

        context.PartitionCdf(0)[0] = 1;
        Assert.Equal(32768 - 19132, DefaultCdfs.Create(0).PartitionCdf(0)[0]);
    }

    [Fact]
    public void Finish_writes_once()
    {
        var encoder = new RangeEncoder();
        encoder.WriteLiteral(5, 3);
        _ = encoder.Finish();
        Assert.Throws<InvalidOperationException>(() => encoder.Finish());
        Assert.Throws<InvalidOperationException>(() => encoder.WriteBool(true, 128));
    }

    private static ushort[][] Cdfs(JsonElement cdfs) =>
        [.. cdfs.EnumerateArray().Select(c => c.EnumerateArray().Select(v => (ushort)v.GetInt32()).ToArray())];
}
