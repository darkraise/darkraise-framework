using System;
using System.IO;
using Darkraise.Games.SpaceRanger.Res.Formats.Hai;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class HaiStreamWriterTests
{
    private static HaiLimits Limits => HaiSourceTests.Limits;

    [Fact]
    public void WriteFrames_IdentityEdit_ReproducesTheHeaderAndFrameBlock()
    {
        var bytes = HaiSourceTests.BuildHai(8, 8, 3, trailing: 40);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            var edit = HaiEdit.Replace(3, 0, ReadFrame(source!, 0));
            using var output = new MemoryStream();

            HaiStreamWriter.WriteFrames(source!, edit, output);

            Assert.Equal(bytes[..(int)source!.TrailingOffset], output.ToArray());
        }
    }

    [Fact]
    public void WriteFrames_PadsASlotThatHasSlack()
    {
        var bytes = HaiSourceTests.BuildHai(4, 4, 2, slack: 32);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            using var output = new MemoryStream();
            HaiStreamWriter.WriteFrames(source!, HaiEdit.Replace(2, 0, ReadFrame(source!, 0)), output);

            Assert.Equal(52 + 2 * source!.Header.FrameSize, output.Length);
            // Re-reading the written bytes must find frame 1 where the header says it is.
            Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(output.ToArray(), Limits, out var round));
            using (round)
            {
                Assert.True(round!.TryReadFrame(1, out var frame));
                Assert.True(source.TryReadFrame(1, out var original));
                Assert.Equal(original!.Indices, frame!.Indices);
            }
        }
    }

    [Fact]
    public void WriteFrames_MovePermutation_ReordersThePayloads()
    {
        var bytes = HaiSourceTests.BuildHai(4, 4, 4);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            var edit = HaiEdit.Move(4, from: 0, to: 2)!.Value;
            using var output = new MemoryStream();

            HaiStreamWriter.WriteFrames(source!, edit, output);

            Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(output.ToArray(), Limits, out var round));
            using (round)
                for (int i = 0; i < 4; i++)
                {
                    Assert.True(round!.TryReadFrame(i, out var written));
                    Assert.True(source.TryReadFrame(edit.Order[i], out var expected));
                    Assert.Equal(expected!.Indices, written!.Indices);
                }
        }
    }

    [Fact]
    public void WriteFrames_ReplacementLandsAtTheOutputPosition()
    {
        var bytes = HaiSourceTests.BuildHai(2, 2, 3);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            var replacement = new HaiFrame(new byte[4], new byte[1024]);
            Array.Fill(replacement.Indices, (byte)0xAB);
            using var output = new MemoryStream();

            HaiStreamWriter.WriteFrames(source!, HaiEdit.Replace(3, 1, replacement), output);

            Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(output.ToArray(), Limits, out var round));
            using (round)
            {
                Assert.True(round!.TryReadFrame(1, out var frame));
                Assert.All(frame!.Indices, b => Assert.Equal(0xAB, b));
            }
        }
    }

    [Fact]
    public void WriteFrames_OrderThatIsNotAPermutation_Throws()
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(HaiSourceTests.BuildHai(2, 2, 3), Limits, out var source));
        using (source)
        {
            var broken = new HaiEdit([0, 0, 1], null, null);
            Assert.Throws<ArgumentException>(() => HaiStreamWriter.WriteFrames(source!, broken, new MemoryStream()));
        }
    }

    private static HaiFrame ReadFrame(HaiSource source, int index)
    {
        Assert.True(source.TryReadFrame(index, out var frame));
        return frame!;
    }
}
