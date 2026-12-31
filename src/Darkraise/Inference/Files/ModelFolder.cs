using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>A folder with the files of one model: the weights, which are opened at once, and the small files beside them.</summary>
internal sealed class ModelFolder : IDisposable
{
    // The first one that is there counts.
    private static readonly (
        string File,
        Func<MappedFile, InferenceLimits, CancellationToken, IWeightContainer> Read
    )[] Formats =
    [
        ("model.bin", static (file, limits, token) => new Ct2Container(file, limits, token)),
        ("pytorch_model.bin", static (file, limits, token) => new PyTorchContainer(file, limits, token)),
    ];

    private readonly string _path;
    private readonly InferenceLimits _limits;

    private ModelFolder(string path, InferenceLimits limits, IWeightContainer weights)
    {
        _path = path;
        _limits = limits;
        Weights = weights;
        Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
    }

    /// <summary>The name of the folder.</summary>
    internal string Name { get; }

    internal IWeightContainer Weights { get; }

    /// <summary>Opens a folder. The file with the weights must not be made shorter until this object is disposed.</summary>
    /// <exception cref="FileFormatException">The weights are damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, it holds no weights, or a file cannot be read.</exception>
    internal static ModelFolder Open(string path, InferenceLimits limits, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        path = Path.GetFullPath(path);
        if (File.Exists(path))
            throw new UnsupportedFormatException(
                $"'{path}' is a file. A model is opened by the folder that holds all its files."
            );
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"There is no folder '{path}'.");
        foreach ((string name, Func<MappedFile, InferenceLimits, CancellationToken, IWeightContainer> read) in Formats)
        {
            string weights = Path.Combine(path, name);
            if (!File.Exists(weights))
                continue;
            MappedFile file = MappedFile.Open(weights);
            try
            {
                return new ModelFolder(path, limits, read(file, limits, cancellationToken));
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        throw new FileNotFoundException(
            $"The folder '{path}' holds no weights that can be read. It needs {string.Join(" or ", Formats.Select(format => format.File))}."
        );
    }

    /// <summary>Reads a small file of the folder, such as <c>config.json</c>; null when it is not there.</summary>
    /// <param name="name">A plain name that the engine knows, never one that a file gave.</param>
    /// <exception cref="InferenceLimitExceededException">The file is larger than <see cref="InferenceLimits.MaxConfigBytes"/>.</exception>
    internal byte[]? ReadFile(string name)
    {
        string path = Path.Combine(_path, name);
        if (!File.Exists(path))
            return null;
        using MappedFile file = MappedFile.Open(path);
        if (file.Length > Math.Min(_limits.MaxConfigBytes, Array.MaxLength))
            throw new InferenceLimitExceededException(
                $"The file {name} has {file.Length} bytes, and {_limits.MaxConfigBytes} are allowed."
            );
        return file.Slice(0, (int)file.Length).ToArray();
    }

    public void Dispose() => Weights.Dispose();
}
