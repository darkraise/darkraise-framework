using Darkraise.Games.SpaceRanger.Cryptography;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ZlibTests
{
    [Fact]
    public void PackZL01_UnpackZL_RoundTrip()
    {
        var original = "Hello, Space Rangers!"u8.ToArray();
        var packed = Zlib.PackZL01(original);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(original, unpacked);
    }

    [Fact]
    public void PackZL02_UnpackZL_RoundTrip()
    {
        var original = "Hello, Space Rangers!"u8.ToArray();
        var packed = Zlib.PackZL02(original);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(original, unpacked);
    }

    [Fact]
    public void PackZL01_StartsWithZL01Signature()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var packed = Zlib.PackZL01(data);

        var sig = BitConverter.ToUInt32(packed, 0);
        Assert.Equal(Zlib.ZL01Signature, sig);
    }

    [Fact]
    public void PackZL02_StartsWithZL02Signature()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var packed = Zlib.PackZL02(data);

        var sig = BitConverter.ToUInt32(packed, 0);
        Assert.Equal(Zlib.ZL02Signature, sig);
    }

    [Fact]
    public void PackZL01_ContainsOriginalSize()
    {
        var data = new byte[] { 10, 20, 30, 40, 50 };
        var packed = Zlib.PackZL01(data);

        // Size is stored as uint at offset 4 (little-endian)
        var storedSize = BitConverter.ToUInt32(packed, 4);
        Assert.Equal((uint)data.Length, storedSize);
    }

    [Fact]
    public void UnpackZL_InvalidSignature_ReturnsNull()
    {
        var invalidData = new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3 };
        var result = Zlib.UnpackZL(invalidData);
        Assert.Null(result);
    }

    [Fact]
    public void PackZL01_LargeData_RoundTrips()
    {
        var data = new byte[10000];
        new Random(42).NextBytes(data);

        var packed = Zlib.PackZL01(data);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(data, unpacked);
    }

    [Fact]
    public void PackZL02_LargeData_RoundTrips()
    {
        var data = new byte[10000];
        new Random(42).NextBytes(data);

        var packed = Zlib.PackZL02(data);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Equal(data, unpacked);
    }

    [Fact]
    public void PackZL01_EmptyData_RoundTrips()
    {
        var packed = Zlib.PackZL01([]);
        var unpacked = Zlib.UnpackZL(packed);

        Assert.NotNull(unpacked);
        Assert.Empty(unpacked);
    }

    [Fact]
    public void ZL01Signature_HasExpectedValue()
    {
        // "ZL01" in ASCII little-endian
        Assert.Equal(0x31304c5au, Zlib.ZL01Signature);
    }

    [Fact]
    public void ZL02Signature_HasExpectedValue()
    {
        // "ZL02" in ASCII little-endian
        Assert.Equal(0x32304c5au, Zlib.ZL02Signature);
    }
}
