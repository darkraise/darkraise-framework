using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// Loop restoration is not ported: libaom's all-intra speed features at speeds 6 and 9 disable both restoration
// filters (speed-features.json), so its sequence header clears enable_restoration and its frame headers carry no
// lr_params. These tests hold the encoder to that, at every speed and quantizer the vectors cover.
public sealed class RestorationTests
{
    public static TheoryData<int> SpeedFeatureCases => Av1Vectors.Indexes("speed-features");

    [Theory]
    [MemberData(nameof(SpeedFeatureCases))]
    public void Wiener_is_off_at_speeds_6_and_9(int index)
    {
        JsonElement vector = Av1Vectors.Load("speed-features")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int speed = input.GetProperty("speed").GetInt32();
        Assert.Contains(speed, new[] { 6, 9 });
        Assert.Equal(1, output.GetProperty("lpf_sf.disable_wiener_filter").GetInt32());

        Assert.False(EncodedEnableRestoration(speed, output.GetProperty("base_qindex").GetInt32()));
    }

    [Theory]
    [MemberData(nameof(SpeedFeatureCases))]
    public void Self_guided_is_off_at_speeds_6_and_9(int index)
    {
        JsonElement vector = Av1Vectors.Load("speed-features")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int speed = input.GetProperty("speed").GetInt32();
        Assert.Contains(speed, new[] { 6, 9 });
        Assert.Equal(1, output.GetProperty("lpf_sf.disable_sgr_filter").GetInt32());

        Assert.False(EncodedEnableRestoration(speed, output.GetProperty("base_qindex").GetInt32()));
    }

    // Encodes a 64x64 4:2:0 gradient and reads enable_restoration from the sequence header OBU it writes.
    internal static bool EncodedEnableRestoration(int speed, int qindex)
    {
        const int Side = 64;
        var y = new Av1Plane(Side, Side, 8);
        var u = new Av1Plane(Side / 2, Side / 2, 8);
        var v = new Av1Plane(Side / 2, Side / 2, 8);
        for (int i = 0; i < y.Samples.Length; i++)
            y.Samples[i] = (ushort)((i % Side) * 3 + (i / Side) % 7 * 11);
        for (int i = 0; i < u.Samples.Length; i++)
        {
            u.Samples[i] = (ushort)(96 + i % 29);
            v.Samples[i] = (ushort)(160 - i % 23);
        }

        var settings = new Av1EncodeSettings { BaseQIndex = qindex, Speed = speed };
        Av1EncodedFrame frame = Av1FrameEncoder.Encode(
            new Av1Picture(y, u, v, Av1ChromaLayout.Y420),
            settings,
            CancellationToken.None
        );
        return ReadEnableRestoration(frame.SequenceHeaderObu);
    }

    // sequence_header_obu (AV1 section 5.5) up to enable_restoration, for the reduced still picture header the encoder
    // writes for a still.
    private static bool ReadEnableRestoration(byte[] obu)
    {
        int offset = 1;
        while ((obu[offset++] & 0x80) != 0) { }

        var r = new Reader(obu, offset);
        r.Skip(3); // seq_profile
        Assert.True(r.Bit()); // still_picture
        Assert.True(r.Bit()); // reduced_still_picture_header
        r.Skip(5); // seq_level_idx[0]
        int widthBits = r.Bits(4) + 1;
        int heightBits = r.Bits(4) + 1;
        r.Skip(widthBits + heightBits);
        r.Skip(3); // use_128x128_superblock, enable_filter_intra, enable_intra_edge_filter
        r.Skip(2); // enable_superres, enable_cdef
        return r.Bit();
    }

    private sealed class Reader(byte[] data, int byteOffset)
    {
        private int _bit = byteOffset * 8;

        internal bool Bit()
        {
            bool bit = ((data[_bit >> 3] >> (7 - (_bit & 7))) & 1) != 0;
            _bit++;
            return bit;
        }

        internal int Bits(int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++)
                value = (value << 1) | (Bit() ? 1 : 0);
            return value;
        }

        internal void Skip(int count) => _bit += count;
    }
}
