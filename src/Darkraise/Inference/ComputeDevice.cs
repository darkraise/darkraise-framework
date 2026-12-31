namespace Darkraise.Inference;

/// <summary>What a model runs on, and why it is not what was asked for.</summary>
/// <param name="Name">The name of the processor or the graphics card.</param>
/// <param name="Backend">The part of the engine that does the arithmetic, such as <c>CPU</c> or <c>Vulkan</c>.</param>
/// <param name="Details">
/// The instruction set and the threads, such as <c>256-bit, 8 threads</c>, and what the program lacks to be faster.
/// </param>
/// <param name="FallbackReason">Why the model runs on the processor although a graphics card was preferred; null otherwise.</param>
public sealed record ComputeDevice(string Name, string Backend, string Details, string? FallbackReason);
