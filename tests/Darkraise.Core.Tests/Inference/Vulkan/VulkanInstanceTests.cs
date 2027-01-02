using Darkraise.Inference;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Tests.Inference.Vulkan;

public sealed class VulkanInstanceTests
{
    [Fact]
    public void TheCardsOfThisMachine_AreThereHoweverOftenTheyAreAskedFor()
    {
        int cards = GpuDevices.List().Count;

        for (int i = 0; i < 100; i++)
            Assert.Equal(cards, GpuDevices.List().Count);
    }

    [Fact]
    public void WithoutALibrary_TheListIsEmpty_AndOpeningSaysWhy()
    {
        VulkanLoader loader = new(_ => 0);

        Assert.Empty(GpuDevices.List(loader));
        OperationResult<VulkanDevice> opened = VulkanDevice.Open(loader, null);
        Assert.Equal((false, "Vulkan is not installed, so no graphics card can be used."), (opened.Success, opened.Message));
    }

    [Theory]
    [InlineData((int)VkResult.VK_ERROR_INCOMPATIBLE_DRIVER, "There is no graphics card with a Vulkan driver.")]
    [InlineData(
        (int)VkResult.VK_ERROR_OUT_OF_HOST_MEMORY,
        "The graphics driver failed: vkCreateInstance gave VK_ERROR_OUT_OF_HOST_MEMORY."
    )]
    public void ADriverThatDoesNotStart_IsNoCard(int result, string reason)
    {
        using FakeDriver driver = new() { Results = { ["vkCreateInstance"] = (VkResult)result } };

        Assert.Empty(GpuDevices.List(driver.Loader));
        Assert.Equal(reason, VulkanDevice.Open(driver.Loader, null).Message);
    }

    [Fact]
    public void WhatFailsAfterTheStart_GivesTheInstanceBack()
    {
        using (FakeDriver without = new())
        {
            Assert.Empty(GpuDevices.List(without.Loader));
            Assert.Equal("There is no graphics card with a Vulkan driver.", VulkanDevice.Open(without.Loader, null).Message);
            Assert.Equal(0, without.LiveInstances);
        }

        using (FakeDriver failing = new(new FakeCard("card")))
        {
            failing.Results["vkEnumeratePhysicalDevices"] = VkResult.VK_ERROR_INITIALIZATION_FAILED;
            Assert.Empty(GpuDevices.List(failing.Loader));
            Assert.Equal(0, failing.LiveInstances);
        }

        using (FakeDriver refusing = new(new FakeCard("card")))
        {
            refusing.Results["vkCreateDevice"] = VkResult.VK_ERROR_INITIALIZATION_FAILED;
            Assert.Contains("vkCreateDevice", VulkanDevice.Open(refusing.Loader, null).Message);
            Assert.Equal(0, refusing.LiveInstances);
        }

        foreach (string function in new[] { "vkCreateDevice", "vkQueueSubmit2" })
        {
            using FakeDriver lacking = new(new FakeCard("card")) { MissingFunction = function };
            Assert.Equal($"The graphics driver has no function {function}.", VulkanDevice.Open(lacking.Loader, null).Message);
            Assert.Equal((0, 0), (lacking.LiveInstances, lacking.LiveDevices));
        }
    }

    [Fact]
    public void AnOldLibrary_IsNoCard()
    {
        using FakeDriver driver = new(new FakeCard("card")) { Version = 1u << 22 | 2u << 12 | 7 };

        Assert.Empty(GpuDevices.List(driver.Loader));
        Assert.Equal(
            "The installed Vulkan library has version 1.2.7; 1.3 is needed.",
            VulkanDevice.Open(driver.Loader, null).Message
        );
    }

    [Fact]
    public void TheList_NamesEveryCardWithItsMemoryAndWhatItLacks()
    {
        using FakeDriver driver = new(
            new FakeCard("old") { Version = 1u << 22 | 1u << 12 | 5, MemoryBytes = 2UL << 30 },
            new FakeCard("busy") { Budget = 3UL << 30, Usage = 1UL << 30 },
            new FakeCard("poor")
            {
                Missing = "shaderInt8",
                Budget = 1,
                Usage = 2,
            }
        );

        Assert.Equal(
            [
                new("old", new(1, 1, 5), 2L << 30, 2L << 30, "Its driver has Vulkan 1.1.5; 1.3 is needed."),
                new("busy", new(1, 3, 0), 4L << 30, 2L << 30, null),
                new("poor", new(1, 3, 0), 4L << 30, 0, "It has no shaderInt8."),
            ],
            GpuDevices.List(driver.Loader)
        );
        Assert.Equal(0, driver.LiveInstances);
    }

    [Theory]
    [InlineData("a queue that computes")]
    [InlineData("bufferDeviceAddress")]
    [InlineData("timelineSemaphore")]
    [InlineData("scalarBlockLayout")]
    [InlineData("shaderInt8")]
    [InlineData("synchronization2")]
    [InlineData("maintenance4")]
    [InlineData("subgroup arithmetic")]
    public void ACardWithoutAFeature_IsRefusedByItsName(string feature)
    {
        using FakeDriver driver = new(new FakeCard("card") { Missing = feature });

        Assert.Equal($"card cannot be used: It has no {feature}.", VulkanDevice.Open(driver.Loader, null).Message);
        Assert.Equal(0, driver.LiveInstances);
    }

    [Theory]
    [InlineData(null, "large")]
    [InlineData("", "large")]
    [InlineData("SMALL", "small")]
    [InlineData("ins", "inside")]
    [InlineData("emulated", "emulated")]
    public void TheBestCardOfTheName_IsTaken(string? name, string expected)
    {
        using FakeDriver driver = new(
            new FakeCard("emulated", VkPhysicalDeviceType.Cpu) { MemoryBytes = 64UL << 30 },
            new FakeCard("inside", VkPhysicalDeviceType.IntegratedGpu) { MemoryBytes = 32UL << 30 },
            new FakeCard("small"),
            new FakeCard("large") { MemoryBytes = 12UL << 30 },
            new FakeCard("largest, but old") { MemoryBytes = 24UL << 30, Missing = "maintenance4" }
        );

        using VulkanDevice device = VulkanDevice.Open(driver.Loader, name).Data!;

        Assert.Equal(expected, device.Physical.Name);
    }

    [Fact]
    public void ANameThatNoCardHas_IsAnsweredWithTheNamesThereAre()
    {
        using FakeDriver driver = new(new FakeCard("emulated", VkPhysicalDeviceType.Cpu), new FakeCard("other"));

        Assert.Equal(
            "No graphics card is called 'GeForce'. This machine has emulated, other.",
            VulkanDevice.Open(driver.Loader, "GeForce").Message
        );
    }

    [Fact]
    public void ACardWithoutGraphicsQueue_IsPreferred_And16BitNumbersNeedBothFeatures()
    {
        using FakeDriver driver = new(new FakeCard("whole"), new FakeCard("half") { Missing = "storageBuffer16BitAccess" });
        using VulkanInstance instance = VulkanInstance.Open(driver.Loader).Data!;

        Assert.Equal((2u, true), (instance.Devices[0].QueueFamily, instance.Devices[0].HasFloat16));
        Assert.Null(instance.Devices[1].WhyUnusable);
        Assert.False(instance.Devices[1].HasFloat16);
    }

    [Fact]
    public void TheCardsOfThisMachine_AreListed()
    {
        using VulkanDevice device = RealCard.Open();

        IReadOnlyList<GpuDevice> cards = GpuDevices.List();

        Assert.Contains(cards, card => card.Name == device.Physical.Name && card.WhyUnusable is null);
        Assert.All(cards, card =>
        {
            Assert.NotEqual("", card.Name);
            Assert.Equal(1, card.ApiVersion.Major);
            Assert.InRange(card.MemoryBytes, 1L << 26, 1L << 42);
            Assert.InRange(card.FreeMemoryBytes, 0, card.MemoryBytes);
        });
    }
}
