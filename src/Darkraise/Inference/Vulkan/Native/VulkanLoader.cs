using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Inference.Vulkan.Native;

/// <summary>The Vulkan library of the system, if there is one. Every function is a pointer that it gives.</summary>
internal sealed unsafe class VulkanLoader
{
    private static readonly Lazy<VulkanLoader> OfSystem = new(() => new VulkanLoader(FindInSystem()));

    private readonly delegate* unmanaged<nint, byte*, nint> _getInstanceProcAddr;

    /// <param name="find">Finds a function of the library by its name; it answers 0 for one that is missing.</param>
    internal VulkanLoader(Func<string, nint> find) =>
        _getInstanceProcAddr = (delegate* unmanaged<nint, byte*, nint>)find("vkGetInstanceProcAddr");

    /// <summary>The library that the graphics driver installed. It is loaded by the first use and stays.</summary>
    internal static VulkanLoader Installed => OfSystem.Value;

    internal bool IsMissing => _getInstanceProcAddr == null;

    /// <summary>A function of an instance, or a global one for instance 0. The answer 0 means that it is missing.</summary>
    internal nint Find(nint instance, string name)
    {
        fixed (byte* text = NullTerminated(name))
            return _getInstanceProcAddr(instance, text);
    }

    /// <exception cref="ComputeDeviceException">The function is missing.</exception>
    internal static nint Require(Func<string, nint> find, string name) =>
        find(name) is var function and not 0
            ? function
            : throw new ComputeDeviceException($"The graphics driver has no function {name}.");

    /// <exception cref="ComputeDeviceException">The result is an error.</exception>
    internal static void Check(VkResult result, string function)
    {
        if (result < 0)
            throw new ComputeDeviceException($"The graphics driver failed: {function} gave {result}.");
    }

    internal static byte[] NullTerminated(string name) => Encoding.ASCII.GetBytes(name + '\0');

    private static Func<string, nint> FindInSystem()
    {
        string[] names =
            OperatingSystem.IsWindows() ? ["vulkan-1.dll"]
            : OperatingSystem.IsMacOS() ? ["libvulkan.1.dylib", "/usr/local/lib/libvulkan.1.dylib", "libMoltenVK.dylib"]
            : ["libvulkan.so.1"];
        foreach (string name in names)
        {
            // On Windows the driver puts the file into the system's folder; one from anywhere else is not wanted.
            if (NativeLibrary.TryLoad(name, typeof(VulkanLoader).Assembly, DllImportSearchPath.System32, out nint library))
                return function => NativeLibrary.TryGetExport(library, function, out nint address) ? address : 0;
        }

        return _ => 0;
    }
}
