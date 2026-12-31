using Darkraise.Inference;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Tests.Inference.Vulkan;

public sealed class VulkanDeviceTests
{
    [Theory]
    [InlineData("vkQueueSubmit2")]
    [InlineData("vkWaitSemaphores")]
    public void ALostCard_RefusesEverythingAfterwards_AndGivesItsObjectsBack(string function)
    {
        using FakeDriver driver = new(new FakeCard("card"));
        VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;
        VulkanRegion region = device.Memory.Allocate(100, "a test");
        VulkanRegion other = device.Memory.Allocate(9 << 20, "a test");
        byte[] bytes = new byte[100];
        driver.Results[function] = VkResult.VK_ERROR_DEVICE_LOST;

        string message = Assert.Throws<ComputeDeviceException>(() => device.Memory.Read(region, 0, bytes)).Message;

        Assert.Equal($"card is lost: {function} gave VK_ERROR_DEVICE_LOST.", message);
        driver.Results.Clear();
        Assert.True(device.IsLost);
        Assert.Equal(message, Assert.Throws<ComputeDeviceException>(() => device.Memory.Read(region, 0, bytes)).Message);
        Assert.Throws<ComputeDeviceException>(() => device.Memory.Upload(region, 1, (_, _) => { }));
        Assert.Throws<ComputeDeviceException>(() => device.Memory.Allocate(1, "a test"));
        other.Dispose();
        device.Dispose();
        region.Dispose();
        Assert.Equal((0, 0, 0, 0), (driver.LiveBuffers, driver.LiveAllocations, driver.LiveDevices, driver.LiveInstances));
    }

    [Fact]
    public void ACardThatHangs_CountsAsLost_AndKeepsWhatItMayStillUse()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;
        VulkanRegion region = device.Memory.Allocate(100, "a test");
        driver.Results["vkWaitSemaphores"] = VkResult.VK_TIMEOUT;

        Assert.Equal(
            "card is lost: it did not end its work within 10 seconds.",
            Assert.Throws<ComputeDeviceException>(() => device.Memory.Read(region, 0, new byte[100])).Message
        );

        int buffers = driver.LiveBuffers;
        region.Dispose();
        device.Dispose();
        Assert.Equal((buffers, 1), (driver.LiveBuffers, driver.LiveDevices));
    }

    [Fact]
    public void ACardThatIsOnlySlow_IsWaitedFor()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;
        nint commands = device.CreateCommands();
        lock (device.Gate)
        {
            ulong last = 0;
            for (int i = 0; i < 4; i++)
                last = device.Submit(commands);
            driver.SlowWaits = 3;

            device.Wait(last);

            Assert.Equal((0, false), (driver.SlowWaits, device.IsLost));
        }
    }

    [Fact]
    public void MemoryThatIsNotThere_IsRefusedWithItsPurpose_AndTheCardStaysUsable()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;
        driver.Results["vkAllocateMemory"] = VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY;

        Assert.Equal(
            "card has no memory for the weight 'w', which needs 67108864 bytes.",
            Assert.Throws<ComputeDeviceException>(() => device.Memory.Allocate(64 << 20, "the weight 'w'")).Message
        );
        Assert.Equal(
            "card gives at most 1073741824 bytes in one piece, but the weight 'w' needs 1073741888.",
            Assert.Throws<ComputeDeviceException>(() => device.Memory.Allocate((1L << 30) + 1, "the weight 'w'")).Message
        );

        Assert.Equal((0, 0), (driver.LiveBuffers, driver.LiveAllocations));
        driver.Results.Clear();
        device.Memory.Allocate(64 << 20, "the weight 'w'").Dispose();
        Assert.False(device.IsLost);
    }

    [Fact]
    public void SmallRegionsShareABlock_WhichIsFreedWithTheLastOfThem()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;

        VulkanRegion first = device.Memory.Allocate(1, "a"),
            second = device.Memory.Allocate(8 << 20, "b"),
            large = device.Memory.Allocate((8 << 20) + 1, "c");

        Assert.Same(first.Block, second.Block);
        Assert.Equal((0, 64), (first.Offset, second.Offset));
        Assert.NotSame(first.Block, large.Block);
        Assert.Equal((8 << 20) + 64, large.Block.Buffer.Bytes);
        for (int i = 0; i < 7; i++)
            device.Memory.Allocate(8 << 20, "d").Dispose();
        Assert.NotSame(first.Block, device.Memory.Allocate(8 << 20, "e").Block);
        Assert.Equal(3, driver.LiveBuffers);
        large.Dispose();
        first.Dispose();
        first.Dispose();
        Assert.Equal(2, driver.LiveBuffers);
        second.Dispose();
        Assert.Equal(1, driver.LiveBuffers);
    }

    [Fact]
    public void WhyTooLarge_KeepsAPartOfTheFreeMemory_AndNamesBothNumbers()
    {
        using FakeDriver driver = new(
            new FakeCard("card")
            {
                MemoryBytes = 6UL << 30,
                Budget = 5UL << 30,
                Usage = 1UL << 30,
            }
        );
        using VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;
        long usable = (long)((4L << 30) * 0.95);

        Assert.Null(device.Memory.WhyTooLarge(usable));
        Assert.Equal(
            "The model needs 9.0 GiB of memory, but may use 3.8 of the 6.0 GiB of card.",
            device.Memory.WhyTooLarge(9L << 30)
        );
        Assert.NotNull(device.Memory.WhyTooLarge(usable + 1));
        Assert.NotNull(device.Memory.WhyTooLarge(Int128.MaxValue));
    }

    [Fact]
    public void AfterDisposal_EverythingIsRefused()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        VulkanDevice device = VulkanDevice.Open(driver.Loader, null).Data!;
        VulkanRegion region = device.Memory.Allocate(100, "a test");

        device.Dispose();
        device.Dispose();
        region.Dispose();

        Assert.Throws<ObjectDisposedException>(() => device.Memory.Allocate(1, "a test"));
        Assert.Throws<ObjectDisposedException>(() => device.Memory.Read(region, 0, new byte[1]));
        Assert.Equal((0, 0, 0, 0), (driver.LiveBuffers, driver.LiveAllocations, driver.LiveDevices, driver.LiveInstances));
    }
}
