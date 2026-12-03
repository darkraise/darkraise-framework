using Darkraise.Games.SpaceRanger.Cryptography;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class CRC32Tests
{
    [Fact]
    public void Calculate_EmptyArray_ReturnsZero()
    {
        var crc = CRC32.Calculate([]);
        Assert.Equal(0u, crc);
    }

    [Fact]
    public void Calculate_KnownData_ReturnsExpectedChecksum()
    {
        // "123456789" has a well-known CRC-32 value: 0xCBF43926
        var data = "123456789"u8.ToArray();
        var crc = CRC32.Calculate(data);
        Assert.Equal(0xCBF43926u, crc);
    }

    [Fact]
    public void Calculate_SingleByte_ReturnsNonZero()
    {
        var crc = CRC32.Calculate([0x42]);
        Assert.NotEqual(0u, crc);
    }

    [Fact]
    public void Calculate_SameData_ReturnsSameResult()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var crc1 = CRC32.Calculate(data);
        var crc2 = CRC32.Calculate(data);
        Assert.Equal(crc1, crc2);
    }

    [Fact]
    public void Calculate_DifferentData_ReturnsDifferentResults()
    {
        var data1 = new byte[] { 1, 2, 3 };
        var data2 = new byte[] { 4, 5, 6 };
        Assert.NotEqual(CRC32.Calculate(data1), CRC32.Calculate(data2));
    }

    [Fact]
    public void Combine_WithZeroLength_ReturnsCrc1()
    {
        var data = new byte[] { 1, 2, 3 };
        var crc1 = CRC32.Calculate(data);
        var result = CRC32.Combine(crc1, 0, 0);
        Assert.Equal(crc1, result);
    }

    [Fact]
    public void Combine_Deterministic_SameInputsSameOutput()
    {
        var crc1 = CRC32.Calculate("Hello"u8.ToArray());
        var crc2 = CRC32.Calculate("World"u8.ToArray());

        var combined1 = CRC32.Combine(crc1, crc2, 5);
        var combined2 = CRC32.Combine(crc1, crc2, 5);

        Assert.Equal(combined1, combined2);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(4, 1)]
    [InlineData(4, 9)]
    [InlineData(3, 2)]
    [InlineData(17, 64)]
    [InlineData(1, 1000)]
    public void Combine_EqualsTheChecksumOfTheJoinedData(int firstLength, int secondLength)
    {
        var first = Enumerable.Range(0, firstLength).Select(i => (byte)(i * 7 + 3)).ToArray();
        var second = Enumerable.Range(0, secondLength).Select(i => (byte)(i * 13 + 1)).ToArray();

        var combined = CRC32.Combine(CRC32.Calculate(first), CRC32.Calculate(second), second.Length);

        Assert.Equal(CRC32.Calculate([.. first, .. second]), combined);
    }

    [Fact]
    public void Combine_DifferentLengths_DifferentResults()
    {
        var crc1 = CRC32.Calculate(new byte[] { 1, 2, 3 });
        var crc2 = CRC32.Calculate(new byte[] { 4, 5, 6 });

        var result1 = CRC32.Combine(crc1, crc2, 3);
        var result2 = CRC32.Combine(crc1, crc2, 5);

        Assert.NotEqual(result1, result2);
    }
}
