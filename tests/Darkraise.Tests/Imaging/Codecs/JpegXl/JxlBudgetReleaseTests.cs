using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Container;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// A decode's budget follows its live buffers across frames: once a frame is decoded and its planes are given back,
// what stays charged is the planes the decoder keeps for later frames (the reference slots and the LF frames). Entropy
// codes, MA trees and other per-frame data are given back with their frame, so a long animation does not pile them up.
public sealed class JxlBudgetReleaseTests
{
    public static TheoryData<string> Animations()
    {
        var rows = new TheoryData<string>();
        foreach (var row in JxlCorpus.Commit.Cases.Where(row => row.GetProperty("area").GetString() == "animation"))
            rows.Add(JxlCorpus.Id(row));
        return rows;
    }

    [Theory]
    [MemberData(nameof(Animations))]
    public void Each_frame_leaves_only_the_planes_kept_for_later_frames(string id)
    {
        JxlCaseFile file = JxlCorpus.Commit.Read(JxlCorpus.Commit.Cases.Single(row => JxlCorpus.Id(row) == id), "input.jxl");
        Assert.SkipWhen(file.Data is null, file.SkipReason ?? "");
        DecodeLimits limits = DecodeLimits.Default;
        var readLimits = new JxlReadLimits(limits.MaxMetadataBytes, limits.MaxItems);
        using IByteSource source = ByteSource.FromMemory(file.Data!);
        var codestream = JxlCodestream.Open(source, readLimits, CancellationToken.None);
        var header = JxlHeader.Read(codestream.Length, codestream.Fetch, readLimits, CancellationToken.None);
        var scan = JxlFrameScan.Read(codestream, header, limits, CancellationToken.None);
        var budget = new JxlDecodeBudget(limits);
        var state = new JxlDecoderState();
        if (scan.Preview is { } preview)
            state.Index = state.Index.Next(preview.Header);

        int index = 0;
        foreach (var frame in scan.Frames)
        {
            var decoded = JxlFrameDecoder.Decode(codestream, frame, header.Codec, budget, state, CancellationToken.None);
            if (decoded is not null)
            {
                foreach (float[] plane in decoded.Color.Concat(decoded.Extra))
                    budget.Release(plane);
            }

            Assert.True(budget.Charged == KeptBytes(state), $"frame {index}: {budget.Charged} charged, {KeptBytes(state)} kept");
            index++;
        }

        Assert.True(index > 0, "no frame decoded");
    }

    // A group's own MA tree (one leaf, predictor zero, every sample 0) and the code its nodes were read with are given
    // back when the group is decoded, leaving its channel's samples.
    [Fact]
    public void A_group_gives_back_its_own_tree()
    {
        var writer = new JxlBitWriter();
        writer.WriteBool(false);
        writer.WriteBool(true);
        writer.WriteBits(0, 2);
        JxlHandBuilt.WriteEntropyHeader(writer, [0, 0, 0, 0, 0, 0], binaryContext: 1);
        writer.WriteBits(0, 1);
        JxlHandBuilt.WriteEntropyHeader(writer, new uint[1]);
        writer.ZeroPadToByte();
        var image = new JxlModularImage(64, 2, 8);
        image.Channels.Add(JxlChannel.Placeholder(64, 2, 0, 0));
        var budget = new JxlDecodeBudget(DecodeLimits.Default);

        var header = JxlModularDecoder.Decode(
            new JxlBitReader(writer.Written.ToArray()),
            image,
            0,
            64,
            64,
            null,
            budget,
            CancellationToken.None
        );

        Assert.False(header!.UseGlobalTree);
        Assert.Equal(64 * 2 * sizeof(int), budget.Charged);
    }

    // A tree read keeps charged its nodes and its leaves' histograms, not the code its nodes were read
    // with or the node array's spare capacity.
    [Fact]
    public void A_tree_keeps_charged_what_it_holds()
    {
        long histograms = 0;
        JxlEntropyCode.Read(new JxlBitReader(JxlHandBuilt.Section(0, 0)), 2, long.MaxValue, charge: bytes => histograms += bytes);
        var budget = new JxlDecodeBudget(DecodeLimits.Default);

        var tree = JxlMaTree.Read(new JxlBitReader(JxlHandBuilt.MaTree(1, 0, 0)), 1 << 20, budget, CancellationToken.None);

        Assert.Equal(3, tree.Nodes.Length);
        Assert.Equal((3 * JxlMaTree.NodeBytes) + histograms, tree.ChargedBytes);
        Assert.Equal(tree.ChargedBytes, budget.Charged);
    }

    private static long KeptBytes(JxlDecoderState state)
    {
        var planes = new HashSet<float[]>();
        foreach (var slot in state.References)
        {
            if (slot is not null)
                planes.UnionWith(slot.Color.Concat(slot.Extra));
        }

        foreach (var dc in state.DcFrames)
        {
            if (dc is not null)
                planes.UnionWith(dc);
        }

        return planes.Sum(plane => (long)plane.Length * sizeof(float));
    }
}
