using Darkraise.Inference.Vulkan.Device;

namespace Darkraise.Tests.Inference.Vulkan;

public sealed class VulkanMemoryTests
{
    [Fact]
    public void AHundredMegabytes_ComeBackAsTheyWent()
    {
        using VulkanDevice device = RealCard.Open();

        SendAndReadBack(device, 100_000_000, 4);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(65, 65)]
    [InlineData(1_000_003, 1)]
    [InlineData(99 * 700_001, 700_001)]
    public void OddSizes_ComeBackAsTheyWent(int bytes, int unit)
    {
        using (FakeDriver driver = new(new FakeCard("card")))
        using (VulkanDevice fake = VulkanDevice.Open(driver.Loader, null).Data!)
            SendAndReadBack(fake, bytes, unit);

        using VulkanDevice device = RealCard.Open();
        SendAndReadBack(device, bytes, unit);
    }

    [Fact]
    public void Neighbours_AreNotTouched_AndAPartIsReadByItsPlace()
    {
        using VulkanDevice device = RealCard.Open();
        VulkanRegion[] regions = [.. Enumerable.Range(0, 5).Select(i => device.Memory.Allocate(1000 + i, "a test"))];
        foreach (int i in new[] { 3, 0, 4, 2, 1 })
            device.Memory.Upload(regions[i], 1, (piece, _) => piece.Fill((byte)(i + 1)));

        for (int i = 0; i < regions.Length; i++)
        {
            byte[] whole = new byte[1000 + i];
            device.Memory.Read(regions[i], 0, whole);
            Assert.True(whole.AsSpan().IndexOfAnyExcept((byte)(i + 1)) < 0, $"region {i} was changed");
        }

        device.Memory.Upload(regions[2], 1, (piece, _) => Fill(piece, 0));
        byte[] part = new byte[100],
            expected = new byte[1002];
        Fill(expected, 0);
        device.Memory.Read(regions[2], 902, part);
        Assert.Equal(expected[902..], part);
        Assert.Throws<ArgumentOutOfRangeException>(() => device.Memory.Read(regions[2], 903, part));
        Assert.Throws<ArgumentOutOfRangeException>(() => device.Memory.Read(regions[2], -1, part));
    }

    [Fact]
    public void AnUploadThatFailsOnTheHost_LeavesTheCardUsable()
    {
        using VulkanDevice device = RealCard.Open();
        VulkanRegion region = device.Memory.Allocate(100, "a test");

        Assert.Throws<ArgumentException>(() => device.Memory.Upload(region, 3, (_, _) => { }));
        Assert.Throws<IOException>(() => device.Memory.Upload(region, 1, (_, _) => throw new IOException("gone")));

        SendAndReadBack(device, 1000, 1);
    }

    [Fact]
    public void ARegionOfAnotherCard_IsRefused()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using VulkanDevice one = VulkanDevice.Open(driver.Loader, null).Data!,
            other = VulkanDevice.Open(driver.Loader, null).Data!;
        VulkanRegion region = other.Memory.Allocate(100, "a test");

        Assert.Throws<ArgumentException>(() => one.Memory.Read(region, 0, new byte[1]));
    }

    [Theory]
    [InlineData(0, 3000, 1000)]
    [InlineData(1000, 40, 5000)]
    [InlineData(40, 1000, 5000)]
    [InlineData(4, 8, 80_000_000)]
    [InlineData(1_000_004, 0, 80_000_000)]
    public void Move_ToAPlaceThatMayOverlap_GivesWhatWasThere(int source, int target, int count)
    {
        byte[] whole = new byte[Math.Max(source, target) + count + 100];
        Fill(whole, 0);
        byte[] expected = [.. whole];
        whole.AsSpan(source, count).CopyTo(expected.AsSpan(target));
        expected.AsSpan(0, 20).CopyTo(expected.AsSpan(20));

        using (FakeDriver driver = new(new FakeCard("card")))
        using (VulkanDevice fake = VulkanDevice.Open(driver.Loader, null).Data!)
            MoveAndReadBack(fake);
        using VulkanDevice device = RealCard.Open();
        MoveAndReadBack(device);

        void MoveAndReadBack(VulkanDevice card)
        {
            using VulkanRegion region = card.Memory.Allocate(whole.Length, "a test");
            card.Memory.Upload(region, 1, (piece, offset) => whole.AsSpan((int)offset, piece.Length).CopyTo(piece));
            card.Memory.Move(region, [(source, target, count), (0, 20, 20)]);
            byte[] received = new byte[whole.Length];
            card.Memory.Read(region, 0, received);
            Assert.True(expected.AsSpan().SequenceEqual(received), "what came back is different");

            card.Memory.Clear(region);
            card.Memory.Read(region, 0, received);
            Assert.False(received.AsSpan().ContainsAnyExcept((byte)0));
        }
    }

    private static void SendAndReadBack(VulkanDevice device, int bytes, int unit)
    {
        byte[] sent = new byte[bytes],
            received = new byte[bytes];
        Fill(sent, 0);
        using VulkanRegion region = device.Memory.Allocate(bytes, "a test");
        long expected = 0;

        device.Memory.Upload(region, unit, (piece, offset) =>
        {
            Assert.Equal((expected, 0), (offset, piece.Length % unit));
            Fill(piece, offset);
            expected += piece.Length;
        });
        device.Memory.Read(region, 0, received);

        Assert.Equal(bytes, expected);
        Assert.True(sent.AsSpan().SequenceEqual(received), "what came back is different");
    }

    // Numbers that do not repeat with the size of a piece.
    private static void Fill(Span<byte> bytes, long offset)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            ulong place = (ulong)(offset + i);
            bytes[i] = (byte)((place * 0x9E3779B97F4A7C15) >> 56);
        }
    }
}
