using Darkraise.Inference.Vulkan.Device;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>Lays out what lives within a run, so that what is not needed any more makes room for later results.</summary>
internal sealed class ScratchLayout
{
    // What is in use in the step that is being placed, in the order of the addresses.
    private readonly List<(long Start, long End, int LastStep)> _live = [];

    /// <summary>The bytes that a run needs.</summary>
    internal long Bytes { get; private set; }

    /// <summary>Takes the first gap that is large enough and stays free from one step to a later one.</summary>
    /// <param name="bytes">The size.</param>
    /// <param name="step">The step that writes there. No later call has an earlier one.</param>
    /// <param name="lastStep">The last step that reads it.</param>
    internal ulong Reserve(long bytes, int step, int lastStep)
    {
        bytes = (bytes + VulkanMemory.Alignment - 1) & -VulkanMemory.Alignment;
        _live.RemoveAll(part => part.LastStep < step);
        long start = 0;
        int place = 0;
        while (place < _live.Count && _live[place].Start - start < bytes)
            start = _live[place++].End;
        _live.Insert(place, (start, start + bytes, lastStep));
        Bytes = Math.Max(Bytes, start + bytes);
        return (ulong)start;
    }
}
