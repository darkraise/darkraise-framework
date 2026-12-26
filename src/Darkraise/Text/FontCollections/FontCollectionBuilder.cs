using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;

namespace Darkraise.Text.FontCollections;

/// <summary>Gathers the fonts of a <see cref="FontCollection"/>. A font that is added twice counts once.</summary>
public sealed class FontCollectionBuilder
{
    // More files than this in one folder tree are not a folder of fonts.
    private const int MaxFiles = 50_000;

    private static readonly string[] Extensions = [".ttf", ".otf", ".ttc", ".otc", ".pfb", ".pfa", ".woff", ".woff2"];

    private readonly List<(string? Path, ReadOnlyMemory<byte> Bytes)> _sources = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>Adds a font given as the bytes of its file, which must not change afterwards.</summary>
    /// <param name="font">The file's bytes.</param>
    /// <returns>The builder.</returns>
    public FontCollectionBuilder Add(ReadOnlyMemory<byte> font)
    {
        _sources.Add((null, font));
        return this;
    }

    /// <summary>Adds a font file.</summary>
    /// <param name="path">Its path.</param>
    /// <returns>The builder.</returns>
    public FontCollectionBuilder AddFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = Path.GetFullPath(path);
        if (_seen.Add(full))
        {
            _sources.Add((full, default));
        }

        return this;
    }

    /// <summary>Adds the font files of a folder and the folders in it, by their names; one that does not exist adds nothing.</summary>
    /// <param name="path">The folder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ImageLimitExceededException">The folder holds more than 50,000 files of fonts.</exception>
    public FontCollectionBuilder AddFolder(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!Directory.Exists(path))
        {
            return this;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            // Deep enough for any folder of fonts, and an end to links that lead back.
            MaxRecursionDepth = 8,
            AttributesToSkip = FileAttributes.System,
        };
        string[] files =
        [
            .. Directory
                .EnumerateFiles(path, "*", options)
                .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                .Take(MaxFiles + 1),
        ];
        if (files.Length > MaxFiles)
        {
            throw new ImageLimitExceededException($"The folder holds more than {MaxFiles} font files.");
        }

        Array.Sort(files, StringComparer.Ordinal);
        foreach (string file in files)
        {
            AddFile(file);
        }

        return this;
    }

    /// <summary>Adds the fonts installed for the machine and the user.</summary>
    /// <returns>The builder.</returns>
    public FontCollectionBuilder AddSystemFonts()
    {
        foreach (string folder in SystemFontFolders.All())
        {
            AddFolder(folder);
        }

        return this;
    }

    /// <summary>Reads what the fonts say about themselves. One that cannot be read is left out and listed.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The collection.</returns>
    public FontCollection Build(CancellationToken cancellationToken = default)
    {
        var fonts = new List<CollectionFont>();
        var skipped = new List<string>();
        foreach ((string? path, ReadOnlyMemory<byte> bytes) in _sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using IByteSource source = path is null ? ByteSource.FromMemory(bytes) : ByteSource.FromFile(path);
                IReadOnlyList<FontInfo> faces = FontFile.ReadInfo(source, new FontLoadOptions(), cancellationToken);
                for (int i = 0; i < faces.Count; i++)
                {
                    fonts.Add(new CollectionFont(path, bytes, i, faces[i]));
                }
            }
            catch (Exception error) when (error is FileFormatException or IOException or UnauthorizedAccessException)
            {
                skipped.Add(path is null ? error.Message : $"{path}: {error.Message}");
            }
        }

        return new FontCollection([.. fonts], [.. skipped]);
    }
}
