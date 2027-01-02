using Darkraise.Imaging;

namespace Darkraise.Inference;

/// <summary>A declared count or size passed a value of <see cref="InferenceLimits"/>: the file may be well formed.</summary>
/// <param name="message">Which limit, and by how much.</param>
public sealed class InferenceLimitExceededException(string message) : FileFormatException(message);

/// <summary>
/// A graphics card that the caller requires is missing or too small, a model does not fit into the memory, or a device failed
/// while it was in use.
/// </summary>
/// <param name="message">What is wrong, for the user.</param>
/// <param name="inner">What caused it, if anything did.</param>
public sealed class ComputeDeviceException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Whether only memory was missing, so that the device still works.</summary>
    internal bool IsOutOfMemory { get; init; }
}
