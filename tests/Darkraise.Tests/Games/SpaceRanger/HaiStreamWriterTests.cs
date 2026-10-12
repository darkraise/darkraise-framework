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
                    Assert.True(source!.TryReadFrame(edit.Order[i], out var expected));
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

    [Fact]
    public void Write_ReproducesAFileWithATrailingRegionByteForByte()
    {
        var bytes = HaiSourceTests.BuildHai(8, 8, 3, trailing: 4096);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            var edit = HaiEdit.Replace(3, 0, ReadFrame(source!, 0));
            using var output = new MemoryStream();

            HaiStreamWriter.Write(source!, edit, output);

            Assert.Equal(bytes, output.ToArray());
        }
    }

    [Fact]
    public void Write_ReorderingKeepsTheTrailingRegionIntact()
    {
        var bytes = HaiSourceTests.BuildHai(4, 4, 4, trailing: 1000);
        var tail = bytes[^1000..];
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            using var output = new MemoryStream();
            HaiStreamWriter.Write(source!, HaiEdit.Move(4, 0, 3)!.Value, output);

            var written = output.ToArray();
            Assert.Equal(bytes.Length, written.Length);
            Assert.Equal(tail, written[^1000..]);
        }
    }

    [Fact]
    public void Write_NoTrailingRegion_ProducesTheFrameBlockAlone()
    {
        var bytes = HaiSourceTests.BuildHai(4, 4, 2);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            using var output = new MemoryStream();
            HaiStreamWriter.Write(source!, HaiEdit.Replace(2, 0, ReadFrame(source!, 0)), output);

            Assert.Equal(bytes.Length, output.Length);
        }
    }

    [Fact]
    public void Write_MatchesHaiWriteHelperOnAnEagerRoundTrip()
    {
        // The eager helper is the behaviour being preserved; the streamed writer must agree with it.
        var bytes = HaiSourceTests.BuildHai(8, 8, 3, trailing: 512);
        var eager = HaiReader.Read(bytes);
        var expected = EagerPreservingTrailing(eager);

        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            using var output = new MemoryStream();
            HaiStreamWriter.Write(source!, HaiEdit.Replace(3, 0, ReadFrame(source!, 0)), output);

            Assert.Equal(expected, output.ToArray());
        }
    }

    [Fact]
    public void WriteFrames_SlotPaddingIsZeroEvenWhenTheSourceSlackIsNot()
    {
        var bytes = HaiSourceTests.BuildHai(4, 4, 2, slack: 32);
        int frameSize = 4 * 4 + 1024 + 32;
        // Dirty the source's slack, so a writer that copied it instead of zero-filling would show.
        for (int f = 0; f < 2; f++)
            Array.Fill(bytes, (byte)0xEE, 52 + f * frameSize + 4 * 4 + 1024, 32);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            using var output = new MemoryStream();
            HaiStreamWriter.WriteFrames(source!, HaiEdit.Replace(2, 0, ReadFrame(source!, 0)), output);

            var written = output.ToArray();
            for (int f = 0; f < 2; f++)
                Assert.All(written.AsSpan(52 + f * frameSize + 4 * 4 + 1024, 32).ToArray(), b => Assert.Equal(0, b));
        }
    }

    [Fact]
    public void WriteFrames_WrongReplacementShape_ThrowsBeforeWritingAnything()
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(HaiSourceTests.BuildHai(2, 2, 3), Limits, out var source));
        using (source)
        {
            var wrongShape = new HaiFrame(new byte[3], new byte[1024]);
            using var output = new MemoryStream();

            Assert.Throws<ArgumentException>(() =>
                HaiStreamWriter.WriteFrames(source!, HaiEdit.Replace(3, 2, wrongShape), output)
            );
            Assert.Equal(0, output.Length);
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(-1)]
    public void WriteFrames_ReplacedIndexOutsideTheAnimation_Throws(int index)
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(HaiSourceTests.BuildHai(2, 2, 3), Limits, out var source));
        using (source)
        {
            var edit = new HaiEdit([0, 1, 2], index, new HaiFrame(new byte[4], new byte[1024]));
            using var output = new MemoryStream();

            Assert.Throws<ArgumentException>(() => HaiStreamWriter.WriteFrames(source!, edit, output));
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void WriteFrames_ReplacedIndexWithoutAFrame_Throws()
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(HaiSourceTests.BuildHai(2, 2, 3), Limits, out var source));
        using (source)
        {
            using var output = new MemoryStream();

            Assert.Throws<ArgumentException>(() => HaiStreamWriter.WriteFrames(source!, new HaiEdit([0, 1, 2], 1, null), output));
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void WriteFrames_FrameWithoutAReplacedIndex_Throws()
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(HaiSourceTests.BuildHai(2, 2, 3), Limits, out var source));
        using (source)
        {
            var edit = new HaiEdit([0, 1, 2], null, new HaiFrame(new byte[4], new byte[1024]));
            using var output = new MemoryStream();

            Assert.Throws<ArgumentException>(() => HaiStreamWriter.WriteFrames(source!, edit, output));
            Assert.Equal(0, output.Length);
        }
    }

    /// <summary>The modder's HaiWriteHelper.WritePreservingTrailing, inlined so the framework test does not
    /// depend on the modder assembly.</summary>
    private static byte[] EagerPreservingTrailing(HaiAnimation animation)
    {
        var body = HaiWriter.Write(animation);
        int trailing = animation.RawBytes.Length - body.Length;
        if (trailing <= 0)
            return body;
        var full = new byte[animation.RawBytes.Length];
        body.CopyTo(full, 0);
        Array.Copy(animation.RawBytes, body.Length, full, body.Length, trailing);
        return full;
    }

    private static HaiFrame ReadFrame(HaiSource source, int index)
    {
        Assert.True(source.TryReadFrame(index, out var frame));
        return frame!;
    }
}
