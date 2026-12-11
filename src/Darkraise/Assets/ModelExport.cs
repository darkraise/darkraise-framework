using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Rendering;

namespace Darkraise.Assets;

/// <summary>A texture the model file holds, and the file name it is extracted to.</summary>
/// <param name="Image">The index of the image in <see cref="Model.Images"/>.</param>
/// <param name="FileName">The file name, unique within the model's textures (letter case ignored).</param>
public readonly record struct EmbeddedTexture(int Image, string FileName);

/// <summary>Saves a view of a model as PNG, extracts the textures a model file holds and writes a model as GLB.</summary>
public static class ModelExport
{
    /// <summary>The longest side <see cref="RenderView"/> accepts.</summary>
    public const int MaxDimension = 8_192;

    /// <summary>
    /// Renders <paramref name="camera"/> at <paramref name="width"/> × <paramref name="height"/> with the view's mode and
    /// wire colour, on a transparent background, with no grid and 2×2 supersampling.
    /// </summary>
    /// <param name="renderer">The renderer that prepared <paramref name="model"/>.</param>
    /// <param name="model">The prepared model.</param>
    /// <param name="camera">The view's camera; a different aspect shows more or less to the sides.</param>
    /// <param name="view">The view's options; only the mode and the wire colour are kept.</param>
    /// <param name="width">The width, 1 to <see cref="MaxDimension"/>.</param>
    /// <param name="height">The height, 1 to <see cref="MaxDimension"/>.</param>
    /// <param name="cancellationToken">Cancels the render.</param>
    /// <returns>The picture in <see cref="PixelFormat.Bgra8"/>, which the caller owns.</returns>
    public static PixelBuffer RenderView(
        IModelRenderer renderer,
        IPreparedModel model,
        ModelCamera camera,
        RenderOptions view,
        int width,
        int height,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaxDimension);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaxDimension);

        var options = new RenderOptions
        {
            Mode = view.Mode,
            WireColor = view.WireColor,
            Supersampling = 2,
        };
        PixelBuffer image = PixelBuffer.Allocate(width, height, PixelFormat.Bgra8);
        try
        {
            renderer.Render(model, camera, image, options, cancellationToken);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    /// <summary>Renders as <see cref="RenderView"/> does and writes the picture as PNG, replacing the file.</summary>
    /// <param name="codecs">The registry holding the PNG codec.</param>
    /// <param name="renderer">The renderer that prepared <paramref name="model"/>.</param>
    /// <param name="model">The prepared model.</param>
    /// <param name="camera">The view's camera.</param>
    /// <param name="view">The view's options.</param>
    /// <param name="width">The width, 1 to <see cref="MaxDimension"/>.</param>
    /// <param name="height">The height, 1 to <see cref="MaxDimension"/>.</param>
    /// <param name="targetPath">The file to write; its folder is created.</param>
    /// <param name="cancellationToken">Cancels the render and the write.</param>
    public static void WriteViewPng(
        CodecRegistry codecs,
        IModelRenderer renderer,
        IPreparedModel model,
        ModelCamera camera,
        RenderOptions view,
        int width,
        int height,
        string targetPath,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(codecs);
        ArgumentNullException.ThrowIfNull(targetPath);
        using PixelBuffer image = RenderView(renderer, model, camera, view, width, height, cancellationToken);
        ImageExport.Write(codecs, image, targetPath, cancellationToken);
    }

    /// <summary>
    /// The images whose bytes the model file holds (a GLB buffer or a data URI), in image order; an image the model
    /// points to as a separate file is not one. Each is named by its image's name, else <c>&lt;model&gt;-&lt;index&gt;</c>,
    /// with the extension of its type; characters a file name cannot hold become <c>_</c>, and a repeated name gets
    /// <c> (2)</c>, <c> (3)</c>.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="modelName">The model's name, usually its file name without the extension.</param>
    /// <returns>The textures.</returns>
    public static IReadOnlyList<EmbeddedTexture> EmbeddedTextures(Model model, string modelName)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(modelName);
        var textures = new List<EmbeddedTexture>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < model.Images.Count; index++)
        {
            ModelImage image = model.Images[index];
            if (image.Uri is not null || image.Data.IsEmpty)
                continue;

            string extension = Extension(image);
            string stem = string.IsNullOrWhiteSpace(image.Name) ? $"{modelName}-{index}" : image.Name;
            if (stem.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                stem = stem[..^extension.Length];
            stem = Safe(stem);
            string name = stem + extension;
            for (int repeat = 2; !taken.Add(name); repeat++)
                name = $"{stem} ({repeat}){extension}";
            textures.Add(new EmbeddedTexture(index, name));
        }

        return textures;
    }

    /// <summary>Writes each texture's bytes, unchanged, into <paramref name="folder"/>, replacing files there.</summary>
    /// <param name="model">The model.</param>
    /// <param name="textures">The textures, from <see cref="EmbeddedTextures"/>.</param>
    /// <param name="folder">The folder; it is created.</param>
    /// <param name="cancellationToken">Cancels between files.</param>
    /// <returns>The number of files written.</returns>
    public static int WriteTextures(
        Model model,
        IReadOnlyList<EmbeddedTexture> textures,
        string folder,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(textures);
        ArgumentNullException.ThrowIfNull(folder);
        Directory.CreateDirectory(folder);
        foreach (EmbeddedTexture texture in textures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.Combine(folder, texture.FileName);
            string partial = target + ".partial";
            try
            {
                File.WriteAllBytes(partial, model.Images[texture.Image].Data.Span);
                File.Move(partial, target, overwrite: true);
            }
            finally
            {
                File.Delete(partial);
            }
        }

        return textures.Count;
    }

    private static string Extension(ModelImage image) =>
        (image.MimeType ?? ModelFiles.Sniff(image.Data.Span)) switch
        {
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            _ => ".bin",
        };

    private static string Safe(string stem)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        Span<char> characters = stem.Length <= 256 ? stackalloc char[stem.Length] : new char[stem.Length];
        for (int i = 0; i < stem.Length; i++)
            characters[i] =
                Array.IndexOf(invalid, stem[i]) >= 0 || stem[i] is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'
                    ? '_'
                    : stem[i];
        return characters.ToString();
    }

    /// <summary>
    /// Writes <paramref name="model"/> as a GLB file at <paramref name="target"/>, replacing it only once the whole file is
    /// written.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="target">The file to write.</param>
    /// <param name="codecs">The codecs that convert images neither PNG nor JPEG to PNG; the default registry when null.</param>
    /// <param name="cancellationToken">Stops the write; <paramref name="target"/> is then left as it was.</param>
    /// <returns>What was converted or left out.</returns>
    public static GlbWriteResult WriteGlb(
        Model model,
        string target,
        CodecRegistry? codecs = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(target);
        string? folder = Path.GetDirectoryName(Path.GetFullPath(target));
        if (folder is not null)
            Directory.CreateDirectory(folder);

        string partial = target + ".partial";
        try
        {
            GlbWriteResult result;
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                result = GlbWriter.Write(model, output, new GlbWriteOptions { Codecs = codecs }, cancellationToken);
            File.Move(partial, target, overwrite: true);
            return result;
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
