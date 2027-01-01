using Darkraise.Inference.Vulkan.Device;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>Lays out what lives within a run, so that what is not needed any more makes room for later results.</summary>
internal sealed class ScratchLayout
{
    // What is in use at the node that is being placed, in the order of the addresses.
    private readonly List<(long Start, long End, int LastNode)> _live = [];

    /// <summary>The bytes that a run needs.</summary>
    internal long Bytes { get; private set; }

    /// <summary>Takes the first gap that is large enough and stays free from one node to a later one.</summary>
    /// <param name="bytes">The size.</param>
    /// <param name="node">The node that writes there. No later call has an earlier one.</param>
    /// <param name="lastNode">The last node that reads it.</param>
    internal ulong Reserve(long bytes, int node, int lastNode)
    {
        bytes = (bytes + VulkanMemory.Alignment - 1) & -VulkanMemory.Alignment;
        _live.RemoveAll(part => part.LastNode < node);
        long start = 0;
        int place = 0;
        while (place < _live.Count && _live[place].Start - start < bytes)
            start = _live[place++].End;
        _live.Insert(place, (start, start + bytes, lastNode));
        Bytes = Math.Max(Bytes, start + bytes);
        return (ulong)start;
    }
}
