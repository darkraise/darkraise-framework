namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;

public class KleiBinaryTests
{
    [Theory]
    [InlineData("wilson", 0x04844EF8u)]
    [InlineData("WILSON", 0x04844EF8u)]
    public void KleiHash_MatchesStoredBankHash(string name, uint expected) => Assert.Equal(expected, KleiHash.Of(name));

    [Fact]
    public void NameTable_AddKeepsFirstNameForAHash()
    {
        var t = new KleiNameTable { Present = false };
        uint h = t.Add("wilson");
        Assert.Equal(h, t.Add("Wilson"));
        Assert.True(t.Present);
        Assert.Single(t.Entries);
        Assert.True(t.TryGetName(h, out var n) && n == "wilson");
    }

    [Fact]
    public void Reader_RoundTripsWriterValuesIncludingNaNBits()
    {
        var w = new KleiWriter();
        w.Raw("TEST"u8);
        w.U32(7);
        w.U8(9);
        float nan = BitConverter.Int32BitsToSingle(0x7FC00123);
        w.F32(nan);
        w.Str("héllo");
        var r = new KleiReader(w.ToArray());
        r.Magic("TEST");
        Assert.Equal(7u, r.U32("a"));
        Assert.Equal(9, r.U8("b"));
        Assert.Equal(0x7FC00123, BitConverter.SingleToInt32Bits(r.F32("c")));
        Assert.Equal("héllo", r.Str("d"));
        r.End();
    }

    [Theory]
    [InlineData(new byte[] { 1, 2 }, "truncated")]
    [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, "negative")]
    [InlineData(new byte[] { 2, 0, 0, 0, 0xC3, 0x28 }, "UTF-8")]
    public void Reader_RejectsBadStrings(byte[] data, string reasonPart)
    {
        var ex = Assert.Throws<DstFormatException>(() => new KleiReader(data).Str("name"));
        Assert.Contains(reasonPart, ex.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Reader_RejectsCountsLargerThanTheBytesLeftAndTrailingBytes()
    {
        Assert.Throws<DstFormatException>(() => new KleiReader([0xFF, 0, 0, 0]).Count("frame", 24));
        var r = new KleiReader([1, 0, 0, 0, 5]);
        r.U32("x");
        var ex = Assert.Throws<DstFormatException>(r.End);
        Assert.Equal(4, ex.Offset);
    }

    [Fact]
    public void DstFormatException_is_a_file_format_exception()
    {
        Exception exception = new DstFormatException(7, "bad");

        Assert.True(exception is Darkraise.Imaging.FileFormatException);
        Assert.Equal("bad (offset 7)", exception.Message);
        var typed = Assert.IsType<DstFormatException>(exception);
        Assert.Equal(7, typed.Offset);
        Assert.Equal("bad", typed.Reason);
    }
}
