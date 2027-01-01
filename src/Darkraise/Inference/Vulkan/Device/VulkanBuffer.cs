using Darkraise.Inference.Vulkan.Native;
using Darkraise.IO;

namespace Darkraise.Inference.Vulkan.Device;

/// <summary>Where the memory of a buffer lies, and who works with it.</summary>
internal enum VulkanMemoryKind
{
    /// <summary>On the card; the host cannot see it.</summary>
    Card,

    /// <summary>In the machine's memory, for what the host writes and the card reads.</summary>
    Upload,

    /// <summary>In the machine's memory, for what the card writes and the host reads.</summary>
    Readback,
}

/// <summary>A piece of memory that shaders reach by its address. It is freed when nothing runs on the card.</summary>
internal sealed unsafe class VulkanBuffer
{
    private readonly VulkanDevice _device;
    private readonly ulong _memory;

    /// <param name="device">The card.</param>
    /// <param name="bytes">The size.</param>
    /// <param name="kind">Where it lies.</param>
    /// <param name="purpose">What it is for, for the message when there is no memory.</param>
    /// <exception cref="ComputeDeviceException">There is not so much memory.</exception>
    internal VulkanBuffer(VulkanDevice device, Int128 bytes, VulkanMemoryKind kind, string purpose)
    {
        _device = device;
        device.RequireUsable();
        VulkanPhysicalDevice card = device.Physical;
        if (bytes > card.MaxBufferBytes)
            throw new ComputeDeviceException(
                $"{card.Name} gives at most {card.MaxBufferBytes} bytes in one piece, but {purpose} needs {bytes}."
            )
            {
                IsOutOfMemory = true,
            };
        Bytes = (long)bytes;
        AllocationHook.Report(Bytes);

        VulkanDeviceFunctions functions = device.Functions;
        VkBufferCreateInfo create = new()
        {
            size = (ulong)Bytes,
            usage =
                VkBufferUsageFlags.StorageBuffer
                | VkBufferUsageFlags.TransferSrc
                | VkBufferUsageFlags.TransferDst
                | VkBufferUsageFlags.IndirectBuffer
                | VkBufferUsageFlags.ShaderDeviceAddress,
            sharingMode = VkSharingMode.Exclusive,
        };
        ulong handle;
        device.Check(functions.vkCreateBuffer(device.Handle, &create, null, &handle), "vkCreateBuffer");
        Handle = handle;
        try
        {
            VkMemoryRequirements needed;
            functions.vkGetBufferMemoryRequirements(device.Handle, handle, &needed);
            VkMemoryAllocateFlagsInfo flags = new() { flags = VkMemoryAllocateFlags.DeviceAddress };
            VkMemoryAllocateInfo allocate = new()
            {
                pNext = &flags,
                allocationSize = needed.size,
                memoryTypeIndex = (uint)FindType(card, needed.memoryTypeBits, kind),
            };
            ulong memory;
            VkResult allocated = functions.vkAllocateMemory(device.Handle, &allocate, null, &memory);
            if (allocated is VkResult.VK_ERROR_OUT_OF_DEVICE_MEMORY or VkResult.VK_ERROR_OUT_OF_HOST_MEMORY)
                throw new ComputeDeviceException($"{card.Name} has no memory for {purpose}, which needs {bytes} bytes.")
                {
                    IsOutOfMemory = true,
                };
            device.Check(allocated, "vkAllocateMemory");
            _memory = memory;
            device.Check(functions.vkBindBufferMemory(device.Handle, handle, memory, 0), "vkBindBufferMemory");

            VkBufferDeviceAddressInfo place = new() { buffer = handle };
            Address = functions.vkGetBufferDeviceAddress(device.Handle, &place);
            if (kind != VulkanMemoryKind.Card)
            {
                void* start;
                device.Check(functions.vkMapMemory(device.Handle, memory, 0, ulong.MaxValue, 0, &start), "vkMapMemory");
                Start = (byte*)start;
            }
        }
        catch
        {
            Free();
            throw;
        }
    }

    internal ulong Handle { get; }

    /// <summary>Where shaders find it.</summary>
    internal ulong Address { get; }

    /// <summary>Where the host finds it; null for memory on the card.</summary>
    internal byte* Start { get; }

    internal long Bytes { get; }

    /// <summary>Gives the memory back. Nothing that runs may still use it (<see cref="VulkanDevice.TryFinish"/>).</summary>
    internal void Free()
    {
        _device.Functions.vkDestroyBuffer(_device.Handle, Handle, null);
        _device.Functions.vkFreeMemory(_device.Handle, _memory, null);
    }

    private static int FindType(VulkanPhysicalDevice card, uint allowed, VulkanMemoryKind kind)
    {
        // Without coherence each write would need a call that makes it visible. Every driver has a coherent kind.
        const VkMemoryPropertyFlags shared = VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent;
        int type = kind switch
        {
            VulkanMemoryKind.Card => card.FindMemoryType(allowed, VkMemoryPropertyFlags.DeviceLocal),
            VulkanMemoryKind.Readback => card.FindMemoryType(allowed, shared | VkMemoryPropertyFlags.HostCached),
            _ => -1,
        };
        if (type < 0 && kind != VulkanMemoryKind.Card)
            type = card.FindMemoryType(allowed, shared);
        return type >= 0 ? type : throw new ComputeDeviceException($"{card.Name} has no memory of the kind {kind}.");
    }
}
