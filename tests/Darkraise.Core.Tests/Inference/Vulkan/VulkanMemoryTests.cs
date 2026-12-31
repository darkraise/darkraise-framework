using System.Runtime.InteropServices;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Inference.Vulkan.Shaders;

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

    // The features that were asked for, the addresses and the barriers are only proved by a shader that runs.
    [Theory]
    [InlineData(1)]
    [InlineData(100_001)]
    public unsafe void AShader_ReadsAndWritesByAddress(int count)
    {
        using VulkanDevice device = RealCard.Open();
        VulkanDeviceFunctions functions = device.Functions;
        VulkanRegion a = device.Memory.Allocate(count * sizeof(float), "a"),
            b = device.Memory.Allocate(count * sizeof(float), "b"),
            y = device.Memory.Allocate(count * sizeof(float), "y");
        device.Memory.Upload(a, 4, (piece, offset) => Count(piece, offset, 1));
        device.Memory.Upload(b, 4, (piece, offset) => Count(piece, offset, 0.5f));

        ulong module,
            layout,
            pipeline;
        uint[] words = ShaderModulesTests.Committed().Words["add"];
        fixed (uint* code = words)
        {
            VkShaderModuleCreateInfo create = new() { codeSize = (nuint)words.Length * 4, pCode = code };
            device.Check(functions.vkCreateShaderModule(device.Handle, &create, null, &module), "vkCreateShaderModule");
        }

        VkPushConstantRange range = new() { stageFlags = VkShaderStageFlags.Compute, size = (uint)sizeof(Push) };
        VkPipelineLayoutCreateInfo createLayout = new() { pushConstantRangeCount = 1, pPushConstantRanges = &range };
        device.Check(functions.vkCreatePipelineLayout(device.Handle, &createLayout, null, &layout), "vkCreatePipelineLayout");
        uint group = 64;
        VkSpecializationMapEntry entry = new() { size = sizeof(uint) };
        VkSpecializationInfo constants = new()
        {
            mapEntryCount = 1,
            pMapEntries = &entry,
            dataSize = sizeof(uint),
            pData = &group,
        };
        fixed (byte* main = "main\0"u8)
        {
            VkComputePipelineCreateInfo create = new()
            {
                layout = layout,
                stage = new()
                {
                    stage = VkShaderStageFlags.Compute,
                    module = module,
                    pName = main,
                    pSpecializationInfo = &constants,
                },
            };
            device.Check(
                functions.vkCreateComputePipelines(device.Handle, 0, 1, &create, null, &pipeline),
                "vkCreateComputePipelines"
            );
        }

        Push push = new()
        {
            A = a.Address,
            B = b.Address,
            Y = y.Address,
            Count = (uint)count,
        };
        lock (device.Gate)
        {
            nint commands = device.CreateCommands();
            device.Begin(commands);
            functions.vkCmdBindPipeline(commands, VkPipelineBindPoint.Compute, pipeline);
            functions.vkCmdPushConstants(commands, layout, VkShaderStageFlags.Compute, 0, (uint)sizeof(Push), &push);
            functions.vkCmdDispatch(commands, (uint)(count + 63) / 64, 1, 1);
            device.Barrier(commands);
            device.End(commands);
            device.Submit(commands);
        }

        float[] sums = new float[count];
        device.Memory.Read(y, 0, MemoryMarshal.AsBytes(sums.AsSpan()));
        lock (device.Gate)
        {
            functions.vkDestroyPipeline(device.Handle, pipeline, null);
            functions.vkDestroyPipelineLayout(device.Handle, layout, null);
            functions.vkDestroyShaderModule(device.Handle, module, null);
        }

        for (int i = 0; i < count; i++)
        {
            if (sums[i] != i * 1.5f)
                Assert.Fail($"number {i} is {sums[i]}, expected {i * 1.5f}");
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

    private static void Count(Span<byte> piece, long offset, float factor)
    {
        Span<float> numbers = MemoryMarshal.Cast<byte, float>(piece);
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = (offset / 4 + i) * factor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public ulong A;
        public ulong B;
        public ulong Y;
        public uint Count;
    }
}
