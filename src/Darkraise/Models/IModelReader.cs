using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Models;

/// <summary>Reads one model format. A reader is stateless and safe to call from several threads at once.</summary>
public interface IModelReader
{
    /// <summary>The format the reader reads.</summary>
    ModelFormatInfo Format { get; }

    /// <summary>Whether the reader takes a file that starts with <paramref name="header"/> and has <paramref name="extension"/>.</summary>
    /// <param name="header">The file's first bytes, up to 16.</param>
    /// <param name="extension">The file's extension with its dot, such as <c>.glb</c>, or null.</param>
    /// <returns>True when the reader recognises the file.</returns>
    bool CanRead(ReadOnlySpan<byte> header, string? extension);

    /// <summary>Reads a model.</summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="options">The limits and the resolver of external files.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The model with its load report.</returns>
    /// <exception cref="FileFormatException">The file is malformed, passes a limit or needs what the reader lacks.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    Model Read(IByteSource source, ModelReadOptions options, CancellationToken cancellationToken = default);
}

/// <summary>A model format.</summary>
/// <param name="Id">A short id, such as <c>gltf</c>.</param>
/// <param name="Name">A display name.</param>
/// <param name="Extensions">The file extensions, with their dots.</param>
public sealed record ModelFormatInfo(string Id, string Name, IReadOnlyList<string> Extensions);
