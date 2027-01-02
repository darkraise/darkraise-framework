using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.Files;

/// <summary>The files of one model: the weights, which are opened at once, and the small files beside them.</summary>
internal sealed class ModelFolder : IDisposable
{
    private const string Ct2File = "model.bin";
    private const string SafetensorsFile = "model.safetensors";
    private const string PyTorchFile = "pytorch_model.bin";
    private const string OnnxFile = "model.onnx";

    // Hidden files are left out: macOS puts notes beside a file under its name with a dot before it.
    private static readonly EnumerationOptions AnyCase = new()
    {
        MatchCasing = MatchCasing.CaseInsensitive,
        IgnoreInaccessible = false,
    };

    private readonly string? _folder;
    private readonly InferenceLimits _limits;

    private ModelFolder(string name, string? folder, InferenceLimits limits, IWeightContainer weights)
    {
        Name = name;
        _folder = folder;
        _limits = limits;
        Weights = weights;
    }

    /// <summary>The name of the folder, or of the file when the model was opened by it.</summary>
    internal string Name { get; }

    internal IWeightContainer Weights { get; }

    /// <summary>
    /// Opens a folder, or a <c>.gguf</c> file, which holds a whole model or is one of its parts. The files with the weights must
    /// not be made shorter until this object is disposed.
    /// </summary>
    /// <exception cref="FileFormatException">The weights are damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">There is no such folder, it holds no weights, or a file cannot be read.</exception>
    internal static ModelFolder Open(string path, InferenceLimits limits, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        path = Path.GetFullPath(path);
        if (File.Exists(path))
        {
            if (!GgufName.IsGguf(path))
                throw new UnsupportedFormatException(
                    $"'{path}' is a file. A model is opened by the folder that holds all its files, or by its .gguf file."
                );
            // What lies beside it can belong to other models.
            GgufName name = GgufName.Parse(path);
            return new ModelFolder(name.Model, folder: null, limits, OpenGguf(name, limits, cancellationToken));
        }

        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"There is no folder '{path}'.");
        return new ModelFolder(
            Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
            path,
            limits,
            OpenWeights(path, limits, cancellationToken)
        );
    }

    /// <summary>
    /// Reads a small file of the folder, such as <c>config.json</c>; null when it is not there, or when the model was opened by a
    /// file, which then holds everything.
    /// </summary>
    /// <param name="name">A plain name that the engine knows, never one that a file gave.</param>
    /// <exception cref="InferenceLimitExceededException">The file is larger than <see cref="InferenceLimits.MaxConfigBytes"/>.</exception>
    internal byte[]? ReadFile(string name) => _folder is null ? null : ReadFile(_folder, name, _limits.MaxConfigBytes);

    /// <summary>Reads a small file of a folder in the folder, as <see cref="ReadFile(string)"/> does.</summary>
    /// <param name="inner">The name of the inner folder, which a file of the model gave.</param>
    /// <param name="name">A plain name that the engine knows.</param>
    /// <exception cref="MalformedFileException">The name of the inner folder is no plain one.</exception>
    /// <exception cref="InferenceLimitExceededException">The file is larger than <see cref="InferenceLimits.MaxConfigBytes"/>.</exception>
    internal byte[]? ReadFile(string inner, string name)
    {
        RequirePlain(inner);
        return _folder is null ? null : ReadFile(Path.Combine(_folder, inner), name, _limits.MaxConfigBytes);
    }

    /// <summary>Opens the weights of a folder in the folder, which the caller disposes.</summary>
    /// <param name="inner">The name of the inner folder, which a file of the model gave.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">The weights are damaged or over a limit, or the name of the folder is no plain one.</exception>
    /// <exception cref="IOException">The inner folder holds no weights, or a file cannot be read.</exception>
    internal IWeightContainer OpenInner(string inner, CancellationToken cancellationToken)
    {
        RequirePlain(inner);
        string folder = Path.Combine(_folder ?? throw new InvalidOperationException("The model is one file."), inner),
            weights = Path.Combine(folder, SafetensorsFile);
        if (File.Exists(weights))
            return OpenAll([weights], files => new SafetensorsContainer(files, places: null, _limits, cancellationToken));
        weights = Path.Combine(folder, PyTorchFile);
        return File.Exists(weights)
            ? OpenAll([weights], files => new PyTorchContainer(files[0], _limits, cancellationToken))
            : throw new FileNotFoundException(
                $"The folder {FileCursor.Quote(inner)} of the model holds no weights. It needs {SafetensorsFile} or {PyTorchFile}.",
                $"{inner}/{SafetensorsFile}"
            );
    }

    /// <summary>
    /// Reads a file with the lists of a tokenizer as <see cref="ReadFile(string)"/> does. It can be longer than the others, so
    /// its limit is <see cref="InferenceLimits.MaxHeaderBytes"/>, the one for the same lists in a <c>.gguf</c> file.
    /// </summary>
    internal byte[]? ReadTokenizerFile(string name) => _folder is null ? null : ReadFile(_folder, name, _limits.MaxHeaderBytes);

    public void Dispose() => Weights.Dispose();

    // A dot at the start can lead out of the folder, and a colon starts a stream or follows a drive on Windows.
    private static void RequirePlain(string inner)
    {
        if (inner.Length == 0 || inner[0] == '.' || inner.Any(c => c is '/' or '\\' or ':' || char.IsControl(c)))
            throw new MalformedFileException(
                $"The files of the model name the folder {FileCursor.Quote(inner)}, which is no plain name of one."
            );
    }

    private static byte[]? ReadFile(string folder, string name, long most)
    {
        string path = Path.Combine(folder, name);
        if (!File.Exists(path))
            return null;
        using MappedFile file = OpenFile(path);
        if (file.Length > Math.Min(most, Array.MaxLength))
            throw new InferenceLimitExceededException($"The file {name} has {file.Length} bytes, and {most} are allowed.");
        return file.Slice(0, (int)file.Length).ToArray();
    }

    // The first kind that is there counts.
    private static IWeightContainer OpenWeights(string folder, InferenceLimits limits, CancellationToken cancellationToken)
    {
        GgufName[] models = [.. Find(folder, "*.gguf").Select(GgufName.Parse).Distinct()];
        if (models.Length > 0)
            return OpenGguf(Single(folder, models, model => model.Model + model.Extension), limits, cancellationToken);

        string weights = Path.Combine(folder, Ct2File);
        if (File.Exists(weights))
            return OpenAll([weights], files => new Ct2Container(files[0], limits, cancellationToken));

        if (ReadFile(folder, SafetensorsIndex.FileName, limits.MaxConfigBytes) is { } json)
        {
            SafetensorsIndex index = SafetensorsIndex.Read(json, limits, cancellationToken);
            return OpenAll(index.Files.Select(name => Path.Combine(folder, name)), files => new SafetensorsContainer(
                files,
                index.Places,
                limits,
                cancellationToken
            ));
        }

        string[] safetensors = File.Exists(weights = Path.Combine(folder, SafetensorsFile))
            ? [weights]
            : Find(folder, "*.safetensors");
        if (safetensors.Length > 0)
            return OpenAll([Single(folder, safetensors, file => Path.GetFileName(file))], files => new SafetensorsContainer(
                files,
                places: null,
                limits,
                cancellationToken
            ));

        weights = Path.Combine(folder, PyTorchFile);
        if (File.Exists(weights))
            return OpenAll([weights], files => new PyTorchContainer(files[0], limits, cancellationToken));

        weights = Path.Combine(folder, OnnxFile);
        if (File.Exists(weights))
            return OpenAll([weights], files => new OnnxContainer(files[0], limits, cancellationToken));

        throw new FileNotFoundException(
            $"The folder '{folder}' holds no weights that can be read. It needs a .gguf file, {Ct2File}, {SafetensorsFile}, {PyTorchFile} or {OnnxFile}."
        );
    }

    private static string[] Find(string folder, string pattern) => Reach(() => Directory.GetFiles(folder, pattern, AnyCase));

    private static MappedFile OpenFile(string path) => Reach(() => MappedFile.Open(path));

    // The BCL has an exception beside IOException for what the user may not read.
    private static T Reach<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (UnauthorizedAccessException e)
        {
            throw new IOException(e.Message, e);
        }
    }

    private static T Single<T>(string folder, T[] found, Func<T, string> nameOf) =>
        found.Length == 1
            ? found[0]
            : throw new UnsupportedFormatException(
                $"The folder '{folder}' holds several files with weights, and which one is meant is not known: {FileCursor.Quote(string.Join(", ", found.Select(nameOf).Order(StringComparer.Ordinal)))}."
            );

    private static IWeightContainer OpenGguf(GgufName model, InferenceLimits limits, CancellationToken cancellationToken) =>
        OpenAll(model.Files, files => new GgufContainer(files, limits, cancellationToken));

    private static IWeightContainer OpenAll(IEnumerable<string> paths, Func<IReadOnlyList<MappedFile>, IWeightContainer> read)
    {
        List<MappedFile> files = [];
        try
        {
            foreach (string path in paths)
                files.Add(OpenFile(path));
            return read(files);
        }
        catch
        {
            foreach (MappedFile file in files)
                file.Dispose();
            throw;
        }
    }
}
