using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class HardeningTests
{
    [Fact]
    public void CheckDimensions_RejectsBombBeforeAllocation()
    {
        Assert.Throws<MalformedFileException>(() => DocumentLimits.CheckDimensions(40_000, 40_000)); // > MaxAxisPixels
        Assert.Throws<MalformedFileException>(() => DocumentLimits.CheckDimensions(30_000, 30_000)); // > 200 MP
        DocumentLimits.CheckDimensions(20_000, 9_000); // 180 MP, within both caps — no throw
    }

    [Fact]
    public void CheckDimensions_ExactlyMaxAxisPixels_PassesWhenWithinTotalPixelCap()
    {
        var height = (int)(DocumentLimits.MaxTotalPixels / DocumentLimits.MaxAxisPixels);
        DocumentLimits.CheckDimensions(DocumentLimits.MaxAxisPixels, height); // no throw
    }

    [Fact]
    public void CheckDimensions_OneOverMaxAxisPixels_Throws()
    {
        var height = (int)(DocumentLimits.MaxTotalPixels / DocumentLimits.MaxAxisPixels);
        Assert.Throws<MalformedFileException>(() =>
            DocumentLimits.CheckDimensions(DocumentLimits.MaxAxisPixels + 1, height)
        );
    }

    [Fact]
    public void CheckDimensions_IntMaxValueInputs_ThrowsWithoutOverflowBypass()
    {
        // Guards against a naive `width * height` (32-bit) product silently wrapping to a
        // small/negative value that would slip past the total-pixel check.
        Assert.Throws<MalformedFileException>(() =>
            DocumentLimits.CheckDimensions(int.MaxValue, int.MaxValue)
        );
    }

    [Fact]
    public void SafeBinaryReader_ThrowsOnOverrun_NeverReadsPastEnd()
    {
        // `SafeBinaryReader` is a ref struct, so it cannot be captured by a lambda passed to
        // Assert.Throws — the sequential reads and the final throwing read all run directly
        // in the test body instead, preserving that Position has already advanced past both
        // successful reads before the overrunning read is attempted.
        byte[] buf = [0x01, 0x02, 0x03, 0x04];
        var r = new SafeBinaryReader(buf);
        Assert.Equal(0x0201u, r.ReadU16LE());
        Assert.Equal(0x0403u, r.ReadU16LE()); // bytes 0x03,0x04 little-endian: s[0] | s[1]<<8

        var threw = false;
        try
        {
            r.ReadU16LE(); // past end
        }
        catch (MalformedFileException)
        {
            threw = true;
        }
        Assert.True(threw);
    }

    [Fact]
    public void SafeBinaryReader_ReadBytes_RejectsNegativeOrOverlongCount()
    {
        byte[] buf = [1, 2, 3];
        Assert.Throws<MalformedFileException>(() => ReadOverlong(buf));
        Assert.Throws<MalformedFileException>(() => ReadNegative(buf));

        // Static local functions build the ref struct reader from the array inside their own
        // frame instead of capturing an outer ref struct local, which a lambda cannot do.
        static void ReadOverlong(byte[] data) => new SafeBinaryReader(data).ReadBytes(4);

        static void ReadNegative(byte[] data) => new SafeBinaryReader(data).ReadBytes(-1);
    }

    [Fact]
    public void SafeBinaryReader_ReadBytes_HugeCountNearIntMaxValue_DoesNotOverflowPositionMath()
    {
        byte[] buf = [1, 2, 3, 4];
        var r = new SafeBinaryReader(buf);
        r.ReadU16LE();
        Assert.Equal(2, r.Position);

        var threw = false;
        try
        {
            // Position(2) + count would overflow a naive 32-bit sum (2 + (int.MaxValue-1) >
            // int.MaxValue); the reader must use long math so this still throws instead of
            // wrapping past the bounds check.
            r.ReadBytes(int.MaxValue - 1);
        }
        catch (MalformedFileException)
        {
            threw = true;
        }
        Assert.True(threw);
        Assert.Equal(2, r.Position); // failed read must not advance position
    }

    [Fact]
    public void SafeBinaryReader_ReadU16AndU32_RespectByteOrder()
    {
        byte[] buf = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];

        var le = new SafeBinaryReader(buf);
        Assert.Equal(0x0201u, le.ReadU16LE());
        Assert.Equal(0x06050403u, le.ReadU32LE());

        var be = new SafeBinaryReader(buf);
        Assert.Equal(0x0102u, be.ReadU16BE());
        Assert.Equal(0x03040506u, be.ReadU32BE());
    }

    [Fact]
    public void SafeBinaryReader_Skip_OverrunThrows()
    {
        byte[] buf = [1, 2, 3];
        var r = new SafeBinaryReader(buf);
        r.Skip(2);
        Assert.Equal(2, r.Position);

        var threw = false;
        try
        {
            r.Skip(2); // only 1 byte remains
        }
        catch (MalformedFileException)
        {
            threw = true;
        }
        Assert.True(threw);
        Assert.Equal(2, r.Position); // failed skip must not advance position
    }

    [Fact]
    public void SafeBinaryReader_Position_TracksAcrossReadsAndSkip()
    {
        byte[] buf = [1, 2, 3, 4, 5, 6, 7, 8];
        var r = new SafeBinaryReader(buf);
        Assert.Equal(0, r.Position);

        r.ReadU8();
        Assert.Equal(1, r.Position);

        r.ReadU16LE();
        Assert.Equal(3, r.Position);

        r.Skip(2);
        Assert.Equal(5, r.Position);

        var rest = r.ReadBytes(3);
        Assert.Equal(3, rest.Length);
        Assert.Equal(8, r.Position);
    }
}
