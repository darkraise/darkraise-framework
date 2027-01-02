using Darkraise.Inference.Vulkan.Device;

namespace Darkraise.Inference.Vulkan;

/// <summary>Memory of a weight or a state, which stays until nobody who took it needs it any more.</summary>
internal sealed class SharedRegion(VulkanRegion region)
{
    private int _users = 1;

    internal VulkanRegion Region => region;

    internal SharedRegion Take()
    {
        Interlocked.Increment(ref _users);
        return this;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _users) == 0)
            region.Dispose();
    }
}
