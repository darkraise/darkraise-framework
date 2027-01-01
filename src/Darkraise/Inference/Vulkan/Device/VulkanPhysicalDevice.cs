using System.Text;
using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference.Vulkan.Device;

/// <summary>What a driver says about one of its devices. Nothing is allocated on it yet.</summary>
internal sealed unsafe class VulkanPhysicalDevice
{
    internal const uint RequiredVersion = 1u << 22 | 3u << 12;
    private const string MemoryBudgetExtension = "VK_EXT_memory_budget";

    private readonly VulkanInstanceFunctions _functions;
    private readonly VkPhysicalDeviceMemoryProperties _memory;
    private readonly VkPhysicalDeviceVulkan11Properties _properties11 = new();
    private readonly bool _givesMemoryBudget;

    internal VulkanPhysicalDevice(nint handle, VulkanInstanceFunctions functions)
    {
        Handle = handle;
        _functions = functions;

        VkPhysicalDeviceProperties properties;
        functions.vkGetPhysicalDeviceProperties(handle, &properties);
        VkPhysicalDeviceMemoryProperties memory;
        functions.vkGetPhysicalDeviceMemoryProperties(handle, &memory);
        _memory = memory;
        Name = TextOf(new ReadOnlySpan<byte>(properties.deviceName, 256));
        ApiVersion = VersionOf(properties.apiVersion);
        IsProcessor = properties.deviceType == VkPhysicalDeviceType.Cpu;
        Rank = properties.deviceType switch
        {
            VkPhysicalDeviceType.DiscreteGpu => 4,
            VkPhysicalDeviceType.IntegratedGpu => 3,
            VkPhysicalDeviceType.VirtualGpu => 2,
            VkPhysicalDeviceType.Cpu => 0,
            _ => 1,
        };
        Limits = properties.limits;
        MainHeap = FindMainHeap(memory);

        // The structures of 1.3 mean nothing to an older driver.
        if (properties.apiVersion < RequiredVersion)
        {
            WhyUnusable = $"Its driver has Vulkan {ApiVersion}; 1.3 is needed.";
            return;
        }

        VkPhysicalDeviceVulkan13Properties properties13 = new();
        fixed (VkPhysicalDeviceVulkan11Properties* properties11 = &_properties11)
        {
            properties11->pNext = &properties13;
            VkPhysicalDeviceProperties2 all = new() { pNext = properties11 };
            functions.vkGetPhysicalDeviceProperties2(handle, &all);
            properties11->pNext = null;
        }

        MaxBufferBytes = (long)
            Math.Min(long.MaxValue, Math.Min(properties13.maxBufferSize, _properties11.maxMemoryAllocationSize));
        QueueFamily = FindQueueFamily();
        _givesMemoryBudget = HasExtension(MemoryBudgetExtension);
        WhyUnusable = FindMissingFeatures(properties13.integerDotProduct4x8BitPackedSignedAccelerated != 0);
    }

    internal nint Handle { get; }

    internal string Name { get; }

    internal Version ApiVersion { get; }

    /// <summary>Whether the driver only imitates a graphics card.</summary>
    internal bool IsProcessor { get; }

    /// <summary>How fast a device of its kind is likely to be; the largest number is the best.</summary>
    internal int Rank { get; }

    internal VkPhysicalDeviceLimits Limits { get; }

    /// <summary>What it lacks; null when a model can run on it.</summary>
    internal string? WhyUnusable { get; }

    /// <summary>Whether a shader can compute with 16-bit numbers and read them from memory.</summary>
    internal bool HasFloat16 { get; private set; }

    /// <summary>Whether the card has an instruction that multiplies four numbers of 8 bits at once and adds them up.</summary>
    internal bool HasIntegerDots { get; private set; }

    /// <summary>The most that one buffer may have.</summary>
    internal long MaxBufferBytes { get; }

    /// <summary>The family of the queue that the engine uses; <see cref="uint.MaxValue"/> when no queue computes.</summary>
    internal uint QueueFamily { get; } = uint.MaxValue;

    /// <summary>What the numbers of the queue's clock are cut to; 0 when it has none.</summary>
    internal ulong TimestampMask { get; private set; }

    /// <summary>The heap that holds the card's own memory.</summary>
    internal int MainHeap { get; }

    internal long MemoryBytes => _memory.memoryHeapCount == 0 ? 0 : (long)_memory.memoryHeaps[MainHeap].size;

    /// <summary>Null when the card gives so many bytes in one buffer, else the reason with both numbers.</summary>
    /// <param name="bytes">The size.</param>
    /// <param name="purpose">What they are for.</param>
    internal string? WhyTooLarge(Int128 bytes, string purpose) =>
        bytes <= MaxBufferBytes
            ? null
            : $"{Name} gives at most {MaxBufferBytes} bytes in one piece, but {purpose} needs {bytes}.";

    /// <summary>What this program may still take of the card's own memory at this moment.</summary>
    internal long ReadFreeMemory()
    {
        if (!_givesMemoryBudget)
            return MemoryBytes;
        VkPhysicalDeviceMemoryBudgetPropertiesEXT budget = new();
        VkPhysicalDeviceMemoryProperties2 all = new() { pNext = &budget };
        _functions.vkGetPhysicalDeviceMemoryProperties2(Handle, &all);
        ulong allowed = budget.heapBudget[MainHeap],
            used = budget.heapUsage[MainHeap];
        return allowed > used ? (long)Math.Min(allowed - used, (ulong)MemoryBytes) : 0;
    }

    /// <summary>The first kind of memory with all the properties; -1 when there is none.</summary>
    /// <param name="allowed">One bit for each kind that will do.</param>
    /// <param name="properties">What the memory has to have. Memory of the card itself comes from its main heap.</param>
    internal int FindMemoryType(uint allowed, VkMemoryPropertyFlags properties)
    {
        for (int i = 0; i < _memory.memoryTypeCount; i++)
        {
            VkMemoryType type = _memory.memoryTypes[i];
            if (
                (allowed >> i & 1) != 0
                && (type.propertyFlags & properties) == properties
                && (type.heapIndex == MainHeap || (properties & VkMemoryPropertyFlags.DeviceLocal) == 0)
            )
                return i;
        }

        return -1;
    }

    internal static Version VersionOf(uint version) =>
        new((int)(version >> 22 & 0x7F), (int)(version >> 12 & 0x3FF), (int)(version & 0xFFF));

    private static int FindMainHeap(in VkPhysicalDeviceMemoryProperties memory)
    {
        int main = 0;
        ulong largest = 0;
        for (int i = 0; i < memory.memoryHeapCount; i++)
        {
            VkMemoryHeap heap = memory.memoryHeaps[i];
            if ((heap.flags & VkMemoryHeapFlags.DeviceLocal) != 0 && heap.size > largest)
                (main, largest) = (i, heap.size);
        }

        return main;
    }

    // A family without graphics is left alone by what draws the screen.
    private uint FindQueueFamily()
    {
        uint count = 0;
        _functions.vkGetPhysicalDeviceQueueFamilyProperties(Handle, &count, null);
        VkQueueFamilyProperties[] families = new VkQueueFamilyProperties[count];
        fixed (VkQueueFamilyProperties* start = families)
            _functions.vkGetPhysicalDeviceQueueFamilyProperties(Handle, &count, start);
        uint found = uint.MaxValue;
        for (uint i = 0; i < count; i++)
        {
            VkQueueFlags flags = families[i].queueFlags;
            if ((flags & VkQueueFlags.Compute) == 0)
                continue;
            bool isAlone = (flags & VkQueueFlags.Graphics) == 0;
            if (isAlone || found == uint.MaxValue)
                found = i;
            if (isAlone)
                break;
        }

        if (found != uint.MaxValue && families[found].timestampValidBits is > 0 and var bits)
            TimestampMask = ulong.MaxValue >> (int)(64 - bits);
        return found;
    }

    private bool HasExtension(string name)
    {
        uint count = 0;
        if (_functions.vkEnumerateDeviceExtensionProperties(Handle, null, &count, null) < 0)
            return false;
        VkExtensionProperties[] extensions = new VkExtensionProperties[count];
        fixed (VkExtensionProperties* start = extensions)
        {
            if (_functions.vkEnumerateDeviceExtensionProperties(Handle, null, &count, start) < 0)
                return false;
            for (uint i = 0; i < count; i++)
            {
                if (TextOf(new ReadOnlySpan<byte>(start[i].extensionName, 256)) == name)
                    return true;
            }
        }

        return false;
    }

    private string? FindMissingFeatures(bool hasFastDots)
    {
        VkPhysicalDeviceVulkan13Features features13 = new();
        VkPhysicalDeviceVulkan12Features features12 = new() { pNext = &features13 };
        VkPhysicalDeviceVulkan11Features features11 = new() { pNext = &features12 };
        VkPhysicalDeviceFeatures2 all = new() { pNext = &features11 };
        _functions.vkGetPhysicalDeviceFeatures2(Handle, &all);
        HasIntegerDots = hasFastDots && features13.shaderIntegerDotProduct != 0;
        HasFloat16 = (features12.shaderFloat16 & features11.storageBuffer16BitAccess) != 0;

        List<string> missing = [];
        Need(QueueFamily != uint.MaxValue, "a queue that computes");
        Need(features12.bufferDeviceAddress != 0, "bufferDeviceAddress");
        Need(features12.timelineSemaphore != 0, "timelineSemaphore");
        Need(features12.scalarBlockLayout != 0, "scalarBlockLayout");
        Need(features12.shaderInt8 != 0, "shaderInt8");
        Need(features13.synchronization2 != 0, "synchronization2");
        Need(features13.maintenance4 != 0, "maintenance4");
        Need(
            (_properties11.subgroupSupportedStages & VkShaderStageFlags.Compute) != 0
                && (_properties11.subgroupSupportedOperations & VkSubgroupFeatureFlags.Arithmetic) != 0,
            "subgroup arithmetic"
        );
        return missing.Count == 0 ? null : $"It has no {string.Join(", ", missing)}.";

        void Need(bool isThere, string feature)
        {
            if (!isThere)
                missing.Add(feature);
        }
    }

    private static string TextOf(ReadOnlySpan<byte> field) =>
        Encoding.UTF8.GetString(field[..(field.IndexOf((byte)0) is var end and >= 0 ? end : field.Length)]);
}
