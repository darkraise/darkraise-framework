using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Inference.Vulkan.Device;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Tests.Inference.Vulkan;

/// <summary>A device that the fake driver has. Everything that the engine needs is there unless a test takes it away.</summary>
internal sealed record FakeCard(string Name, VkPhysicalDeviceType Type = VkPhysicalDeviceType.DiscreteGpu)
{
    public uint Version { get; init; } = VulkanPhysicalDevice.RequiredVersion;

    public ulong MemoryBytes { get; init; } = 4UL << 30;

    public ulong? Budget { get; init; }

    public ulong Usage { get; init; }

    public ulong MaxAllocation { get; init; } = 1UL << 30;

    /// <summary>Whether its queue can tell the time.</summary>
    public bool HasClock { get; init; }

    /// <summary>Whether it multiplies 8-bit numbers quickly.</summary>
    public bool HasIntegerDots { get; init; }

    /// <summary>The field of a feature structure that is not set, or the name of another part.</summary>
    public string? Missing { get; init; }
}

/// <summary>
/// A graphics driver without a graphics card. Copies and fills happen when they are recorded, no shader runs, and a submission ends at once, or never,
/// or with an error. It works for the thread that made it and for those that this one starts later; a function that nobody asked it
/// to imitate does nothing.
/// </summary>
internal sealed unsafe class FakeDriver : IDisposable
{
    private static readonly AsyncLocal<FakeDriver?> Made = new();

    private readonly Dictionary<ulong, ulong> _buffers = [];
    private readonly Dictionary<ulong, nint> _memory = [];
    private readonly Dictionary<ulong, nint> _places = [];
    private ulong _lastHandle;
    private ulong _submitted;
    private ulong _finished;

    internal FakeDriver(params FakeCard[] cards)
    {
        Cards = cards;
        Made.Value = this;
        Loader = new VulkanLoader(name =>
            name == "vkGetInstanceProcAddr" ? (nint)(delegate* unmanaged<nint, byte*, nint>)&Find : 0
        );
    }

    internal FakeCard[] Cards { get; }

    internal VulkanLoader Loader { get; }

    internal uint Version { get; init; } = VulkanPhysicalDevice.RequiredVersion;

    internal string? MissingFunction { get; init; }

    /// <summary>What a function gives instead of success.</summary>
    internal Dictionary<string, VkResult> Results { get; } = [];

    /// <summary>How many waits end too early, each after one more submission has ended.</summary>
    internal int SlowWaits { get; set; }

    /// <summary>What a card with a clock says that each submission took.</summary>
    internal ulong Milliseconds { get; set; }

    internal int LiveInstances { get; private set; }

    internal int LiveDevices { get; private set; }

    internal int LiveBuffers => _buffers.Count;

    internal int LiveAllocations => _memory.Count;

    private static FakeDriver? Current => Made.Value;

    public void Dispose()
    {
        foreach (nint memory in _memory.Values)
            NativeMemory.Free((void*)memory);
        _memory.Clear();
        Made.Value = null;
    }

    private static VkResult ResultOf([CallerMemberName] string function = "") =>
        Current!.Results.GetValueOrDefault("vk" + function);

    [UnmanagedCallersOnly]
    private static nint Find(nint owner, byte* name)
    {
        string text = Marshal.PtrToStringUTF8((nint)name)!;
        if (text == Current!.MissingFunction)
            return 0;
        return text switch
        {
            "vkEnumerateInstanceVersion" => (nint)(delegate* unmanaged<uint*, VkResult>)&EnumerateInstanceVersion,
            "vkCreateInstance" => (nint)(delegate* unmanaged<void*, void*, nint*, VkResult>)&CreateInstance,
            "vkDestroyInstance" => (nint)(delegate* unmanaged<nint, void*, void>)&DestroyInstance,
            "vkEnumeratePhysicalDevices" => (nint)(delegate* unmanaged<nint, uint*, nint*, VkResult>)&EnumeratePhysicalDevices,
            "vkGetPhysicalDeviceProperties" => (nint)(delegate* unmanaged<nint, VkPhysicalDeviceProperties*, void>)&GetProperties,
            "vkGetPhysicalDeviceProperties2" => (nint)
                (delegate* unmanaged<nint, VkPhysicalDeviceProperties2*, void>)&GetProperties2,
            "vkGetPhysicalDeviceFeatures2" => (nint)(delegate* unmanaged<nint, VkPhysicalDeviceFeatures2*, void>)&GetFeatures2,
            "vkGetPhysicalDeviceMemoryProperties" => (nint)
                (delegate* unmanaged<nint, VkPhysicalDeviceMemoryProperties*, void>)&GetMemoryProperties,
            "vkGetPhysicalDeviceMemoryProperties2" => (nint)
                (delegate* unmanaged<nint, VkPhysicalDeviceMemoryProperties2*, void>)&GetMemoryProperties2,
            "vkGetPhysicalDeviceQueueFamilyProperties" => (nint)
                (delegate* unmanaged<nint, uint*, VkQueueFamilyProperties*, void>)&GetQueueFamilies,
            "vkEnumerateDeviceExtensionProperties" => (nint)
                (delegate* unmanaged<nint, byte*, uint*, VkExtensionProperties*, VkResult>)&EnumerateExtensions,
            "vkCreateDevice" => (nint)(delegate* unmanaged<nint, void*, void*, nint*, VkResult>)&CreateDevice,
            "vkDestroyDevice" => (nint)(delegate* unmanaged<nint, void*, void>)&DestroyDevice,
            "vkGetDeviceProcAddr" => (nint)(delegate* unmanaged<nint, byte*, nint>)&Find,
            "vkQueueSubmit2" => (nint)(delegate* unmanaged<nint, uint, VkSubmitInfo2*, ulong, VkResult>)&QueueSubmit2,
            "vkWaitSemaphores" => (nint)(delegate* unmanaged<nint, void*, ulong, VkResult>)&WaitSemaphores,
            "vkGetSemaphoreCounterValue" => (nint)(delegate* unmanaged<nint, ulong, ulong*, VkResult>)&GetSemaphoreCounterValue,
            "vkCreateBuffer" => (nint)(delegate* unmanaged<nint, VkBufferCreateInfo*, void*, ulong*, VkResult>)&CreateBuffer,
            "vkDestroyBuffer" => (nint)(delegate* unmanaged<nint, ulong, void*, void>)&DestroyBuffer,
            "vkGetBufferMemoryRequirements" => (nint)
                (delegate* unmanaged<nint, ulong, VkMemoryRequirements*, void>)&GetBufferMemoryRequirements,
            "vkAllocateMemory" => (nint)
                (delegate* unmanaged<nint, VkMemoryAllocateInfo*, void*, ulong*, VkResult>)&AllocateMemory,
            "vkFreeMemory" => (nint)(delegate* unmanaged<nint, ulong, void*, void>)&FreeMemory,
            "vkBindBufferMemory" => (nint)(delegate* unmanaged<nint, ulong, ulong, ulong, VkResult>)&BindBufferMemory,
            "vkMapMemory" => (nint)(delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, VkResult>)&MapMemory,
            "vkCmdCopyBuffer" => (nint)(delegate* unmanaged<nint, ulong, ulong, uint, VkBufferCopy*, void>)&CopyBuffer,
            "vkCmdFillBuffer" => (nint)(delegate* unmanaged<nint, ulong, ulong, ulong, uint, void>)&FillBuffer,
            "vkCreateComputePipelines" => (nint)
                (delegate* unmanaged<nint, ulong, uint, void*, void*, ulong*, VkResult>)&CreateComputePipelines,
            "vkCreateQueryPool" => (nint)(delegate* unmanaged<nint, void*, void*, ulong*, VkResult>)&CreateQueryPool,
            "vkGetQueryPoolResults" => (nint)
                (delegate* unmanaged<nint, ulong, uint, uint, nuint, ulong*, ulong, uint, VkResult>)&GetQueryPoolResults,
            _ => (nint)(delegate* unmanaged<VkResult>)&DoNothing,
        };
    }

    [UnmanagedCallersOnly]
    private static VkResult DoNothing() => VkResult.VK_SUCCESS;

    [UnmanagedCallersOnly]
    private static VkResult EnumerateInstanceVersion(uint* version)
    {
        *version = Current!.Version;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static VkResult CreateInstance(void* create, void* allocator, nint* instance)
    {
        if (ResultOf() is < 0 and var error)
            return error;
        Current!.LiveInstances++;
        *instance = 1;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static void DestroyInstance(nint instance, void* allocator) => Current!.LiveInstances--;

    [UnmanagedCallersOnly]
    private static VkResult EnumeratePhysicalDevices(nint instance, uint* count, nint* devices)
    {
        for (int i = 0; devices != null && i < *count; i++)
            devices[i] = i;
        *count = (uint)Current!.Cards.Length;
        return ResultOf();
    }

    [UnmanagedCallersOnly]
    private static void GetProperties(nint device, VkPhysicalDeviceProperties* properties)
    {
        FakeCard card = Current!.Cards[device];
        *properties = new() { apiVersion = card.Version, deviceType = card.Type };
        properties->limits.timestampPeriod = 1;
        Encoding.UTF8.GetBytes(card.Name, new Span<byte>(properties->deviceName, 255));
    }

    [UnmanagedCallersOnly]
    private static void GetProperties2(nint device, VkPhysicalDeviceProperties2* properties)
    {
        FakeCard card = Current!.Cards[device];
        var properties11 = (VkPhysicalDeviceVulkan11Properties*)properties->pNext;
        properties11->subgroupSupportedStages = VkShaderStageFlags.Compute;
        properties11->subgroupSupportedOperations = card.Missing == "subgroup arithmetic" ? 0 : VkSubgroupFeatureFlags.Arithmetic;
        properties11->maxMemoryAllocationSize = card.MaxAllocation;
        var properties13 = (VkPhysicalDeviceVulkan13Properties*)properties11->pNext;
        properties13->maxBufferSize = ulong.MaxValue;
        properties13->integerDotProduct4x8BitPackedSignedAccelerated = card.HasIntegerDots ? 1u : 0;
    }

    [UnmanagedCallersOnly]
    private static void GetFeatures2(nint device, VkPhysicalDeviceFeatures2* features)
    {
        FakeCard card = Current!.Cards[device];
        uint Has(string feature) => card.Missing == feature ? 0u : 1;
        var features11 = (VkPhysicalDeviceVulkan11Features*)features->pNext;
        var features12 = (VkPhysicalDeviceVulkan12Features*)features11->pNext;
        var features13 = (VkPhysicalDeviceVulkan13Features*)features12->pNext;
        features11->storageBuffer16BitAccess = Has("storageBuffer16BitAccess");
        features12->shaderFloat16 = Has("shaderFloat16");
        features12->bufferDeviceAddress = Has("bufferDeviceAddress");
        features12->timelineSemaphore = Has("timelineSemaphore");
        features12->scalarBlockLayout = Has("scalarBlockLayout");
        features12->shaderInt8 = Has("shaderInt8");
        features13->shaderIntegerDotProduct = Has("shaderIntegerDotProduct");
        features13->synchronization2 = Has("synchronization2");
        features13->maintenance4 = Has("maintenance4");
    }

    // The machine's memory comes first, as on real cards.
    [UnmanagedCallersOnly]
    private static void GetMemoryProperties(nint device, VkPhysicalDeviceMemoryProperties* memory)
    {
        *memory = new() { memoryTypeCount = 2, memoryHeapCount = 2 };
        memory->memoryHeaps[0].size = 64UL << 30;
        memory->memoryHeaps[1] = new() { size = Current!.Cards[device].MemoryBytes, flags = VkMemoryHeapFlags.DeviceLocal };
        memory->memoryTypes[0].propertyFlags = VkMemoryPropertyFlags.HostVisible | VkMemoryPropertyFlags.HostCoherent;
        memory->memoryTypes[1] = new() { propertyFlags = VkMemoryPropertyFlags.DeviceLocal, heapIndex = 1 };
    }

    [UnmanagedCallersOnly]
    private static void GetMemoryProperties2(nint device, VkPhysicalDeviceMemoryProperties2* memory)
    {
        var budget = (VkPhysicalDeviceMemoryBudgetPropertiesEXT*)memory->pNext;
        budget->heapBudget[1] = Current!.Cards[device].Budget!.Value;
        budget->heapUsage[1] = Current.Cards[device].Usage;
    }

    [UnmanagedCallersOnly]
    private static void GetQueueFamilies(nint device, uint* count, VkQueueFamilyProperties* families)
    {
        bool computes = Current!.Cards[device].Missing != "a queue that computes";
        if (families != null)
        {
            families[0].queueFlags = VkQueueFlags.Graphics | (computes ? VkQueueFlags.Compute : 0);
            families[1].queueFlags = 0;
            families[2].queueFlags = computes ? VkQueueFlags.Compute : 0;
            families[2].timestampValidBits = Current.Cards[device].HasClock ? 40u : 0;
        }

        *count = 3;
    }

    [UnmanagedCallersOnly]
    private static VkResult EnumerateExtensions(nint device, byte* layer, uint* count, VkExtensionProperties* extensions)
    {
        if (extensions != null)
            "VK_EXT_memory_budget\0"u8.CopyTo(new Span<byte>(extensions->extensionName, 256));
        *count = Current!.Cards[device].Budget is null ? 0u : 1;
        return ResultOf();
    }

    [UnmanagedCallersOnly]
    private static VkResult CreateDevice(nint physical, void* create, void* allocator, nint* device)
    {
        if (ResultOf() is < 0 and var error)
            return error;
        Current!.LiveDevices++;
        *device = 1;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static void DestroyDevice(nint device, void* allocator) => Current!.LiveDevices--;

    [UnmanagedCallersOnly]
    private static VkResult QueueSubmit2(nint queue, uint count, VkSubmitInfo2* submits, ulong fence)
    {
        if (ResultOf() is < 0 and var error)
            return error;
        Current!._submitted = submits->pSignalSemaphoreInfos->value;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static VkResult WaitSemaphores(nint device, void* wait, ulong timeout)
    {
        if (ResultOf() is not VkResult.VK_SUCCESS and var other)
            return other;
        if (Current!.SlowWaits > 0)
        {
            Current.SlowWaits--;
            Current._finished++;
            return VkResult.VK_TIMEOUT;
        }

        Current._finished = Current._submitted;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static VkResult GetSemaphoreCounterValue(nint device, ulong semaphore, ulong* value)
    {
        *value = Current!._finished;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static VkResult CreateBuffer(nint device, VkBufferCreateInfo* create, void* allocator, ulong* buffer)
    {
        *buffer = ++Current!._lastHandle;
        Current._buffers[*buffer] = create->size;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static void DestroyBuffer(nint device, ulong buffer, void* allocator) => Current!._buffers.Remove(buffer);

    [UnmanagedCallersOnly]
    private static void GetBufferMemoryRequirements(nint device, ulong buffer, VkMemoryRequirements* needed) =>
        *needed = new()
        {
            size = Current!._buffers[buffer],
            alignment = 64,
            memoryTypeBits = 3,
        };

    [UnmanagedCallersOnly]
    private static VkResult AllocateMemory(nint device, VkMemoryAllocateInfo* allocate, void* allocator, ulong* memory)
    {
        if (ResultOf() is < 0 and var error)
            return error;
        *memory = ++Current!._lastHandle;
        Current._memory[*memory] = (nint)NativeMemory.AllocZeroed((nuint)allocate->allocationSize);
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static void FreeMemory(nint device, ulong memory, void* allocator)
    {
        if (Current!._memory.Remove(memory, out nint start))
            NativeMemory.Free((void*)start);
    }

    [UnmanagedCallersOnly]
    private static VkResult BindBufferMemory(nint device, ulong buffer, ulong memory, ulong offset)
    {
        Current!._places[buffer] = Current._memory[memory];
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static VkResult MapMemory(nint device, ulong memory, ulong offset, ulong size, uint flags, void** start)
    {
        *start = (void*)Current!._memory[memory];
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static void CopyBuffer(nint commands, ulong source, ulong target, uint count, VkBufferCopy* copy) =>
        Buffer.MemoryCopy(
            (byte*)Current!._places[source] + copy->srcOffset,
            (byte*)Current._places[target] + copy->dstOffset,
            copy->size,
            copy->size
        );

    [UnmanagedCallersOnly]
    private static void FillBuffer(nint commands, ulong target, ulong offset, ulong size, uint number) =>
        new Span<uint>((byte*)Current!._places[target] + offset, (int)(size / sizeof(uint))).Fill(number);

    // Other threads call it too, which have no driver.
    [UnmanagedCallersOnly]
    private static VkResult CreateComputePipelines(
        nint device,
        ulong cache,
        uint count,
        void* create,
        void* allocator,
        ulong* pipelines
    )
    {
        *pipelines = 1;
        return VkResult.VK_SUCCESS;
    }

    [UnmanagedCallersOnly]
    private static VkResult CreateQueryPool(nint device, void* create, void* allocator, ulong* pool)
    {
        *pool = 1;
        return VkResult.VK_SUCCESS;
    }

    // The clock starts again within each submission.
    [UnmanagedCallersOnly]
    private static VkResult GetQueryPoolResults(
        nint device,
        ulong pool,
        uint first,
        uint count,
        nuint bytes,
        ulong* times,
        ulong step,
        uint flags
    )
    {
        for (uint i = 0; i < count; i += 2)
        {
            times[i] = (1UL << 40) - 1;
            times[i + 1] = Current!.Milliseconds * 1_000_000 - 1;
        }

        return VkResult.VK_SUCCESS;
    }
}
