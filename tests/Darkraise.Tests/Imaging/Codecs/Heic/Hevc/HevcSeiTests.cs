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
}
