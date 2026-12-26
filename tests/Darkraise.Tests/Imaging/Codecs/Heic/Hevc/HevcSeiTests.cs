using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

public sealed class HevcSeiTests
{
    // The prefix SEI tools/conformance/heic_generate.py writes into a depth item's auxC (depth_subtype), whose values
    // libheif reads back as written: uniform inverse Z, z_near 0.5, z_far 3.0, d_min 0.25, d_max 12.5, view 0.
    private static readonly byte[] DepthSei = Convert.FromHexString("4e01b109fc7802004740221cc0");

    [Fact]
    public void The_depth_representation_SEI_reads_to_the_values_written()
    {
        var reader = new HevcHeaderReader();
        reader.Accept(HevcNalUnit.Parse(DepthSei), CancellationToken.None);

        HevcDepthRepresentation depth = Assert.IsType<HevcDepthRepresentation>(reader.DepthRepresentation);
        Assert.Equal(new HevcDepthRepresentation(0, 0, 0.5, 3.0, 0.25, 12.5, depth.NonlinearModel), depth);
        Assert.Empty(depth.NonlinearModel);
    }

    [Fact]
    public void A_payload_size_past_the_unit_is_malformed()
    {
        byte[] sei = (byte[])DepthSei.Clone();
        sei[3] = 200;

        Assert.Throws<MalformedFileException>(() =>
            new HevcHeaderReader().Accept(HevcNalUnit.Parse(sei), CancellationToken.None)
        );
    }

    // depth_representation_type 3 with a nonlinear model of 65,537 entries, each a one-bit ue(v): the payload holds
    // them, but the model is refused before an array of that many entries is made.
    [Fact]
    public void A_nonlinear_model_over_65536_entries_is_malformed()
    {
        var bits = new List<bool>();
        void Put(uint value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
                bits.Add(((value >> i) & 1) != 0);
        }
        void Ue(uint value)
        {
            int length = 32 - System.Numerics.BitOperations.LeadingZeroCount(value + 1);
            Put(0, length - 1);
            Put(value + 1, length);
        }

        Put(0, 4);
        Ue(3);
        Ue(65_536);
        for (int i = 0; i <= 65_536; i++)
            Ue(0);
        bits.Add(true);
        while (bits.Count % 8 != 0)
            bits.Add(false);
        var payload = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++)
        {
            if (bits[i])
                payload[i / 8] |= (byte)(0x80 >> (i % 8));
        }

        var rbsp = new List<byte> { 177 };
        int size = payload.Length;
        for (; size >= 255; size -= 255)
            rbsp.Add(255);
        rbsp.Add((byte)size);
        rbsp.AddRange(payload);
        rbsp.Add(0x80);
        var nal = new List<byte> { 0x4E, 0x01 };
        int zeros = 0;
        foreach (byte b in rbsp)
        {
            if (zeros == 2 && b <= 3)
            {
                nal.Add(3);
                zeros = 0;
            }
            nal.Add(b);
            zeros = b == 0 ? zeros + 1 : 0;
        }

        MalformedFileException error = Assert.Throws<MalformedFileException>(() =>
            new HevcHeaderReader().Accept(HevcNalUnit.Parse([.. nal]), CancellationToken.None)
        );
        Assert.Contains("65,536", error.Message);
    }
}
