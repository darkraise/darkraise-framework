using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Darkraise.Games.SpaceRanger.Res.Formats.Hai;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class HaiSourceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hai-source").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    internal static HaiLimits Limits => new(MaxPixelsPerFrame: 16_777_216, MaxPaletteBytes: 1 << 20, MaxFrames: 65_535);

    /// <summary>A structurally valid HAI: 52-byte header, then frameSize bytes per frame, then trailing.
    /// The modder's <c>HaiTest.BuildHai</c> is a copy (the modder cannot reference this test assembly); both pin
    /// <see cref="BuildHaiDigest"/>, so changing either one fails its own repo until the other matches.</summary>
    internal static byte[] BuildHai(int width, int height, int count, int palSize = 1024, int slack = 0, int trailing = 0)
    {
        int frameSize = width * height + palSize + slack;
        var bytes = new byte[52 + count * frameSize + trailing];
        void U32(int offset, uint value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
        U32(0, 0x04210420u);
        U32(4, (uint)width);
        U32(8, (uint)height);
        U32(12, (uint)width);
        U32(16, (uint)count);
        U32(20, (uint)frameSize);
        U32(24, 1);
        U32(28, 8);
        U32(48, (uint)palSize);
        for (int f = 0; f < count; f++)
        {
            int at = 52 + f * frameSize;
            for (int i = 0; i < width * height; i++)
                bytes[at + i] = (byte)((f + i) & 0xFF);
            for (int i = 0; i < palSize; i++)
                bytes[at + width * height + i] = (byte)((f * 3 + i) & 0xFF);
        }
        for (int i = 0; i < trailing; i++)
            bytes[52 + count * frameSize + i] = (byte)(i & 0xFF);
        return bytes;
    }

    internal const string BuildHaiDigest = "59E4044CA9630F5C6B2E4E7B89051544306A42E1553439B03167424122663E04";

    [Fact]
    public void BuildHai_MatchesTheDigestTheModderCopyPins() =>
        Assert.Equal(BuildHaiDigest, Convert.ToHexString(SHA256.HashData(BuildHai(2, 1, 2, palSize: 4, slack: 1, trailing: 3))));

    internal string WriteFixture(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void TryOpen_FileBacked_ReadsHeaderAndTrailingArithmetic()
    {
        var path = WriteFixture("ok.hai", BuildHai(16, 16, 4, trailing: 300));

        var outcome = HaiSource.TryOpen(path, Limits, out var source);

        Assert.Equal(HaiOpenOutcome.Ok, outcome);
        Assert.NotNull(source);
        using (source)
        {
            Assert.Equal(16, source!.Header.Width);
            Assert.Equal(16, source.Header.Height);
            Assert.Equal(1024, source.Header.PalSize);
            Assert.Equal(4, source.FrameCount);
            Assert.Equal(52 + 4 * (16 * 16 + 1024), source.TrailingOffset);
            Assert.Equal(300, source.TrailingLength);
            Assert.True(source.IsOpen);
        }
    }

    [Fact]
    public void TryOpen_ArrayBacked_MatchesFileBacked()
    {
        var bytes = BuildHai(8, 8, 2);

        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            Assert.Equal(2, source!.FrameCount);
            Assert.Equal(0, source.TrailingLength);
        }
    }

    [Fact]
    public void TryOpen_ArrayBacked_DoesNotMutateTheCallersArray()
    {
        var bytes = BuildHai(8, 8, 1);
        var before = (byte[])bytes.Clone();

        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
            Assert.Equal(before, bytes);
    }

    [Fact]
    public void TryOpen_WrongMagic_IsNotHai()
    {
        var bytes = BuildHai(8, 8, 1);
        BitConverter.GetBytes(0x04210421u).CopyTo(bytes, 0);

        Assert.Equal(HaiOpenOutcome.NotHai, HaiSource.TryOpen(bytes, Limits, out var source));
        Assert.Null(source);
    }

    [Fact]
    public void TryOpen_ShortSourceWithTheMagic_IsMalformed()
    {
        var bytes = BuildHai(8, 8, 1)[..20];
        var path = Path.Combine(_dir, "short.hai");
        File.WriteAllBytes(path, bytes);

        Assert.Equal(HaiOpenOutcome.MalformedHeader, HaiSource.TryOpen(bytes, Limits, out var fromBytes));
        Assert.Null(fromBytes);
        Assert.Equal(HaiOpenOutcome.MalformedHeader, HaiSource.TryOpen(path, Limits, out var fromFile));
        Assert.Null(fromFile);
    }

    [Fact]
    public void TryOpen_ShortSourceWithoutTheMagic_IsNotHai()
    {
        byte[] bytes = [1, 2, 3, 4, 5, 6];
        byte[] tiny = [0x20, 0x04];
        var path = Path.Combine(_dir, "other.hai");
        File.WriteAllBytes(path, bytes);

        Assert.Equal(HaiOpenOutcome.NotHai, HaiSource.TryOpen(bytes, Limits, out _));
        Assert.Equal(HaiOpenOutcome.NotHai, HaiSource.TryOpen(tiny, Limits, out _));
        Assert.Equal(HaiOpenOutcome.NotHai, HaiSource.TryOpen(path, Limits, out _));
    }

    [Fact]
    public void TryOpen_ZeroFrameCount_IsMalformed()
    {
        var bytes = BuildHai(8, 8, 1);
        BitConverter.GetBytes(0u).CopyTo(bytes, 16);

        Assert.Equal(HaiOpenOutcome.MalformedHeader, HaiSource.TryOpen(bytes, Limits, out _));
    }

    [Fact]
    public void TryOpen_TruncatedFrameBlock_IsMalformed()
    {
        var bytes = BuildHai(8, 8, 3);
        Array.Resize(ref bytes, bytes.Length - 10);

        Assert.Equal(HaiOpenOutcome.MalformedHeader, HaiSource.TryOpen(bytes, Limits, out _));
    }

    [Fact]
    public void TryOpen_PaletteBeyondTheLimit_IsPaletteTooLarge()
    {
        var bytes = BuildHai(4, 4, 1, palSize: 4096);
        var tight = Limits with { MaxPaletteBytes = 2048 };

        Assert.Equal(HaiOpenOutcome.PaletteTooLarge, HaiSource.TryOpen(bytes, tight, out _));
    }

    [Fact]
    public void TryOpen_FrameBeyondThePixelLimit_IsFrameTooLarge()
    {
        var bytes = BuildHai(64, 64, 1);
        var tight = Limits with { MaxPixelsPerFrame = 1024 };

        Assert.Equal(HaiOpenOutcome.FrameTooLarge, HaiSource.TryOpen(bytes, tight, out _));
    }

    [Fact]
    public void TryOpen_TooManyFrames_IsTooManyFrames()
    {
        var bytes = BuildHai(2, 2, 40);
        var tight = Limits with { MaxFrames = 8 };

        Assert.Equal(HaiOpenOutcome.TooManyFrames, HaiSource.TryOpen(bytes, tight, out _));
    }

    [Fact]
    public void TryOpen_MissingFile_IsIo()
    {
        Assert.Equal(HaiOpenOutcome.Io, HaiSource.TryOpen(Path.Combine(_dir, "absent.hai"), Limits, out var source));
        Assert.Null(source);
    }

    [Fact]
    public void TryReadFrame_MatchesTheEagerReaderByteForByte()
    {
        var bytes = BuildHai(16, 16, 5, trailing: 64);
        var eager = HaiReader.Read(bytes);
        var path = WriteFixture("parity.hai", bytes);

        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            for (int i = 0; i < eager.Frames.Count; i++)
            {
                Assert.True(source!.TryReadFrame(i, out var frame));
                Assert.Equal(eager.Frames[i].Indices, frame!.Indices);
                Assert.Equal(eager.Frames[i].Palette, frame.Palette);
            }
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    public void TryReadFrame_OutOfRange_IsFalse(int index)
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(BuildHai(4, 4, 5), Limits, out var source));
        using (source)
        {
            Assert.False(source!.TryReadFrame(index, out var frame));
            Assert.Null(frame);
        }
    }

    [Fact]
    public void CopyFrameTo_WritesTheWholeSlotPayload()
    {
        var bytes = BuildHai(8, 8, 3, slack: 16);
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(bytes, Limits, out var source));
        using (source)
        {
            using var destination = new MemoryStream();
            source!.CopyFrameTo(1, destination);

            // Payload only: indices + palette, not the slack that pads the slot.
            Assert.Equal(8 * 8 + 1024, destination.Length);
            Assert.True(source.TryReadFrame(1, out var frame));
            Assert.Equal(frame!.Indices.Concat(frame.Palette).ToArray(), destination.ToArray());
        }
    }

    [Fact]
    public void CopyTrailingTo_CopiesTheRegionVerbatim()
    {
        var bytes = BuildHai(4, 4, 2, trailing: 777);
        var expected = bytes[^777..];
        var path = WriteFixture("trailing.hai", bytes);

        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            using var destination = new MemoryStream();
            source!.CopyTrailingTo(destination);
            Assert.Equal(expected, destination.ToArray());
        }
    }

    [Fact]
    public void CopyTrailingTo_NoTrailingRegion_WritesNothing()
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(BuildHai(4, 4, 2), Limits, out var source));
        using (source)
        {
            using var destination = new MemoryStream();
            source!.CopyTrailingTo(destination);
            Assert.Equal(0, destination.Length);
        }
    }

    [Fact]
    public void Close_KeepsMetadataReadableAndRefusesReads()
    {
        var path = WriteFixture("close.hai", BuildHai(8, 8, 3, trailing: 12));
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            source!.Close();

            Assert.False(source.IsOpen);
            Assert.Equal(3, source.FrameCount);
            Assert.Equal(12, source.TrailingLength);
            Assert.False(source.TryReadFrame(0, out _));
            Assert.Throws<InvalidOperationException>(() => source.CopyFrameTo(0, new MemoryStream()));
        }
    }

    [Fact]
    public void Close_ReleasesTheHandle()
    {
        var path = WriteFixture("replace.hai", BuildHai(8, 8, 2));
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            // Exclusive open, NOT File.Replace: the source opens with FileShare.Delete precisely so a
            // rename can proceed while it is held, which makes File.Replace succeed either way and prove
            // nothing about whether the handle was released.
            Assert.Throws<IOException>(() => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None).Dispose());

            source!.Close();

            using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.True(exclusive.CanRead);
        }
    }

    [Fact]
    public void Reopen_AfterAnUnchangedFile_IsOk()
    {
        var path = WriteFixture("reopen.hai", BuildHai(8, 8, 2));
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            source!.Close();

            Assert.Equal(HaiOpenOutcome.Ok, source.Reopen());
            Assert.True(source.IsOpen);
            Assert.True(source.TryReadFrame(1, out _));
        }
    }

    [Fact]
    public void Reopen_WhenOnlyThePaletteSizeChanged_IsChangedAndStaysClosed()
    {
        // Slack in the frame slot lets palSize grow while frameSize and file length stay identical, so a
        // comparison that omits palette size would hand out stale metadata.
        var path = WriteFixture("palette.hai", BuildHai(8, 8, 2, palSize: 1024, slack: 256));
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            source!.Close();
            var changed = BuildHai(8, 8, 2, palSize: 1280, slack: 0);
            File.WriteAllBytes(path, changed);

            Assert.Equal(HaiOpenOutcome.Changed, source.Reopen());
            Assert.False(source.IsOpen);
            Assert.Equal(1024, source.Header.PalSize);
        }
    }

    [Fact]
    public void Reopen_WhenTheFrameCountChanged_IsChanged()
    {
        var path = WriteFixture("count.hai", BuildHai(8, 8, 2));
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            source!.Close();
            File.WriteAllBytes(path, BuildHai(8, 8, 3));

            Assert.Equal(HaiOpenOutcome.Changed, source.Reopen());
            Assert.Equal(2, source.FrameCount);
        }
    }

    [Fact]
    public void Reopen_WhenTheFileVanished_IsIoAndStaysClosed()
    {
        var path = WriteFixture("gone.hai", BuildHai(8, 8, 1));
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(path, Limits, out var source));
        using (source)
        {
            source!.Close();
            File.Delete(path);

            Assert.Equal(HaiOpenOutcome.Io, source.Reopen());
            Assert.False(source.IsOpen);
            Assert.Equal(1, source.FrameCount);
        }
    }

    [Fact]
    public void Reopen_OnAnArrayBackedSource_IsOk()
    {
        Assert.Equal(HaiOpenOutcome.Ok, HaiSource.TryOpen(BuildHai(4, 4, 1), Limits, out var source));
        using (source)
        {
            source!.Close();
            Assert.Equal(HaiOpenOutcome.Ok, source.Reopen());
            Assert.True(source.IsOpen);
        }
    }

    [Fact]
    public void Reopen_AfterDispose_Throws()
    {
        HaiSource.TryOpen(BuildHai(4, 4, 1), Limits, out var source);
        source!.Dispose();

        Assert.Throws<ObjectDisposedException>(() => source.Reopen());
    }
}
