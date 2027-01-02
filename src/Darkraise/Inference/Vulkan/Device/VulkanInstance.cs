using Darkraise.Inference.Vulkan.Native;

namespace Darkraise.Inference.Vulkan.Device;

/// <summary>The connection of this program to the installed graphics drivers, and the devices that they have.</summary>
internal sealed unsafe class VulkanInstance : IDisposable
{
    private static VulkanInstance? _kept;

    private readonly VulkanLoader _loader;
    private bool _isDisposed;

    private VulkanInstance(VulkanLoader loader, nint handle, VulkanInstanceFunctions functions)
    {
        _loader = loader;
        Handle = handle;
        Functions = functions;

        uint count = 0;
        VulkanLoader.Check(functions.vkEnumeratePhysicalDevices(handle, &count, null), "vkEnumeratePhysicalDevices");
        nint[] devices = new nint[count];
        fixed (nint* start = devices)
            VulkanLoader.Check(functions.vkEnumeratePhysicalDevices(handle, &count, start), "vkEnumeratePhysicalDevices");
        Devices = [.. devices.Take((int)count).Select(device => new VulkanPhysicalDevice(device, functions))];
    }

    internal nint Handle { get; }

    internal VulkanInstanceFunctions Functions { get; }

    /// <summary>The devices of all drivers, also those that cannot be used.</summary>
    internal IReadOnlyList<VulkanPhysicalDevice> Devices { get; }

    /// <summary>Connects to the drivers. The failure of this result says why there are none.</summary>
    internal static OperationResult<VulkanInstance> Open(VulkanLoader loader)
    {
        if (nint.Size != 8)
            return OperationResult.Fail<VulkanInstance>("A 32-bit program cannot use a graphics card.");
        if (loader.IsMissing)
            return OperationResult.Fail<VulkanInstance>("Vulkan is not installed, so no graphics card can be used.");

        try
        {
            return OperationResult.Ok(Connect(loader));
        }
        catch (ComputeDeviceException e)
        {
            return OperationResult.Fail<VulkanInstance>(e.Message);
        }
    }

    /// <summary>
    /// The best device that can be used: a card of its own before one inside the processor, then the one with more memory. A
    /// driver that computes on the processor is slower than the engine's own backend, so it is taken only by its name.
    /// </summary>
    /// <param name="name">A part of the device's name, in letters of any size; null or empty for every device.</param>
    internal OperationResult<VulkanPhysicalDevice> Choose(string? name)
    {
        bool isNamed = !string.IsNullOrEmpty(name);
        VulkanPhysicalDevice[] candidates =
        [
            .. Devices.Where(device =>
                isNamed ? device.Name.Contains(name!, StringComparison.OrdinalIgnoreCase) : !device.IsProcessor
            ),
        ];
        VulkanPhysicalDevice? best = candidates
            .Where(device => device.WhyUnusable is null)
            .OrderByDescending(device => device.Rank)
            .ThenByDescending(device => device.MemoryBytes)
            .FirstOrDefault();
        if (best is not null)
            return OperationResult.Ok(best);
        if (candidates is [{ } first, ..])
            return OperationResult.Fail<VulkanPhysicalDevice>($"{first.Name} cannot be used: {first.WhyUnusable}");
        return OperationResult.Fail<VulkanPhysicalDevice>(
            isNamed && Devices.Count > 0
                ? $"No graphics card is called '{name}'. This machine has {string.Join(", ", Devices.Select(device => device.Name))}."
                : "There is no graphics card with a Vulkan driver."
        );
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;
        // The library unloads the drivers with the last instance, and NVIDIA's can be loaded only a few dozen times in a process.
        if (_loader == VulkanLoader.Installed && Interlocked.CompareExchange(ref _kept, this, null) is null)
            return;
        Functions.vkDestroyInstance(Handle, null);
    }

    private static VulkanInstance Connect(VulkanLoader loader)
    {
        VulkanGlobalFunctions global = new(name => loader.Find(0, name));
        uint version;
        VulkanLoader.Check(global.vkEnumerateInstanceVersion(&version), "vkEnumerateInstanceVersion");
        if (version < VulkanPhysicalDevice.RequiredVersion)
            throw new ComputeDeviceException(
                $"The installed Vulkan library has version {VulkanPhysicalDevice.VersionOf(version)}; 1.3 is needed."
            );

        VkApplicationInfo application = new() { apiVersion = VulkanPhysicalDevice.RequiredVersion };
        VkInstanceCreateInfo create = new() { pApplicationInfo = &application };
        nint created;
        VkResult result = global.vkCreateInstance(&create, null, &created);
        if (result == VkResult.VK_ERROR_INCOMPATIBLE_DRIVER)
            throw new ComputeDeviceException("There is no graphics card with a Vulkan driver.");
        VulkanLoader.Check(result, "vkCreateInstance");

        nint handle = created;
        try
        {
            return new VulkanInstance(loader, handle, new VulkanInstanceFunctions(name => loader.Find(handle, name)));
        }
        catch
        {
            if (loader.Find(handle, "vkDestroyInstance") is var destroy and not 0)
                ((delegate* unmanaged<nint, void*, void>)destroy)(handle, null);
            throw;
        }
    }
}
