using Darkraise.Games.SpaceRanger.Cryptography;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class BitEndianConverterTests
{
    [Fact]
    public void GetBytes_Int_LittleEndian_MatchesBitConverter()
    {
        var value = 0x01020304;
        var expected = BitConverter.GetBytes(value);
        var result = BitEndianConverter.GetBytes(value, littleEndian: true);

        if (BitConverter.IsLittleEndian)
            Assert.Equal(expected, result);
        else
            Assert.Equal(expected.Reverse().ToArray(), result);
    }

    [Fact]
    public void GetBytes_Int_BigEndian_IsReversedFromLittleEndian()
    {
        var value = 0x01020304;
        var le = BitEndianConverter.GetBytes(value, littleEndian: true);
        var be = BitEndianConverter.GetBytes(value, littleEndian: false);

        Assert.Equal(le.Reverse().ToArray(), be);
    }

    [Fact]
    public void GetBytes_UInt_LittleEndian_Returns4Bytes()
    {
        var result = BitEndianConverter.GetBytes(42u, littleEndian: true);
        Assert.Equal(4, result.Length);
    }

    [Fact]
    public void GetBytes_Short_Returns2Bytes()
    {
        var result = BitEndianConverter.GetBytes((short)256, littleEndian: true);
        Assert.Equal(2, result.Length);
    }

    [Fact]
    public void GetBytes_Long_Returns8Bytes()
    {
        var result = BitEndianConverter.GetBytes(123456789L, littleEndian: true);
        Assert.Equal(8, result.Length);
    }

    [Fact]
    public void GetBytes_Bool_Returns1Byte()
    {
        var result = BitEndianConverter.GetBytes(true, littleEndian: true);
        Assert.Single(result);
    }

    [Fact]
    public void GetBytes_Double_Returns8Bytes()
    {
        var result = BitEndianConverter.GetBytes(3.14, littleEndian: true);
        Assert.Equal(8, result.Length);
    }

    [Fact]
    public void GetBytes_Float_Returns4Bytes()
    {
        var result = BitEndianConverter.GetBytes(3.14f, littleEndian: true);
        Assert.Equal(4, result.Length);
    }

    [Fact]
    public void GetBytes_UShort_BigEndian_IsReversed()
    {
        var value = (ushort)0x0102;
        var le = BitEndianConverter.GetBytes(value, littleEndian: true);
        var be = BitEndianConverter.GetBytes(value, littleEndian: false);
        Assert.Equal(le.Reverse().ToArray(), be);
    }

    [Fact]
    public void GetBytes_ULong_BigEndian_IsReversed()
    {
        var value = 0x0102030405060708UL;
        var le = BitEndianConverter.GetBytes(value, littleEndian: true);
        var be = BitEndianConverter.GetBytes(value, littleEndian: false);
        Assert.Equal(le.Reverse().ToArray(), be);
    }
}
