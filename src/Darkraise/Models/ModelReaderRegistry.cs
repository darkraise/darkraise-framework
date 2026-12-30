using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models.Fbx;
using Darkraise.Models.Gltf;
using Darkraise.Models.Wavefront;

namespace Darkraise.Models;

/// <summary>The model readers, in order; a read uses the first that recognises the file.</summary>
public sealed class ModelReaderRegistry
{
    /// <summary>Creates a registry of <paramref name="readers"/>.</summary>
    /// <param name="readers">The readers, first asked first.</param>
    public ModelReaderRegistry(IEnumerable<IModelReader> readers)
    {
        ArgumentNullException.ThrowIfNull(readers);
        Readers = [.. readers];
    }

    /// <summary>The readers, first asked first.</summary>
    public IReadOnlyList<IModelReader> Readers { get; }

    /// <summary>A registry of every reader in core.</summary>
    /// <returns>The registry.</returns>
    public static ModelReaderRegistry CreateDefault() => new([new GltfReader(), new FbxReader(), new ObjReader()]);

    /// <summary>The first reader that recognises the file, or null.</summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="extensionHint">The file's extension with its dot, or null.</param>
    /// <returns>The reader, or null when none recognises the file.</returns>
    public IModelReader? Find(IByteSource source, string? extensionHint)
    {
        ArgumentNullException.ThrowIfNull(source);
        Span<byte> header = stackalloc byte[16];
        int read = source.ReadAt(0, header);
        foreach (IModelReader reader in Readers)
        {
            if (reader.CanRead(header[..read], extensionHint))
                return reader;
        }

        return null;
    }

    /// <summary>Reads a model with the first reader that recognises it.</summary>
    /// <param name="source">The file's bytes.</param>
    /// <param name="extensionHint">The file's extension with its dot, or null.</param>
    /// <param name="options">The limits and resolver; <see cref="ModelReadOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The model.</returns>
    /// <exception cref="UnsupportedFormatException">No reader recognises the file.</exception>
    /// <exception cref="FileFormatException">The reader refused the file.</exception>
    public Model Read(
        IByteSource source,
        string? extensionHint = null,
        ModelReadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        IModelReader reader =
            Find(source, extensionHint) ?? throw new UnsupportedFormatException("No model reader recognises the file.");
        return reader.Read(source, options ?? ModelReadOptions.Default, cancellationToken);
    }

    /// <summary>
    /// Reads the model file at <paramref name="path"/>. External files it names resolve beside it, unless
    /// <paramref name="options"/> brings its own resolver.
    /// </summary>
    /// <param name="path">The model file.</param>
    /// <param name="options">The limits and resolver; <see cref="ModelReadOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The model.</returns>
    /// <exception cref="UnsupportedFormatException">No reader recognises the file.</exception>
    /// <exception cref="FileFormatException">The reader refused the file.</exception>
    public Model ReadFile(string path, ModelReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        options ??= ModelReadOptions.Default;
        if (options.ResolveFile is null)
            options = options with { ResolveFile = relative => Open(Path.Combine(folder, relative)) };
        using IByteSource source = ByteSource.FromFile(path);
        return Read(source, Path.GetExtension(path), options, cancellationToken);
    }

    private static IByteSource? Open(string path) => File.Exists(path) ? ByteSource.FromFile(path) : null;
}
