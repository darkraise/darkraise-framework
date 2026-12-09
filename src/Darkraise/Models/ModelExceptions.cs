using Darkraise.Imaging;

namespace Darkraise.Models;

/// <summary>A declared count or size passed a <see cref="ModelLimits"/> value: the file may be well formed.</summary>
/// <param name="message">Which limit, and by how much.</param>
public sealed class ModelLimitExceededException(string message) : FileFormatException(message);

/// <summary>The model requires an extension the reader does not support.</summary>
/// <param name="extension">The extension's name.</param>
public sealed class UnsupportedModelExtensionException(string extension)
    : FileFormatException($"The model requires the extension '{extension}', which is not supported.")
{
    /// <summary>The extension's name, such as <c>KHR_draco_mesh_compression</c>.</summary>
    public string Extension { get; } = extension;
}
