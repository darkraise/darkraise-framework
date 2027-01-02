using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;

namespace Darkraise.Text.FontCollections;

/// <summary>One face of a <see cref="FontCollection"/>.</summary>
public sealed class CollectionFont
{
    private readonly ReadOnlyMemory<byte> _bytes;

    // A family set in many weights is one face, held while any of them is used.
    private readonly WeakReference<FontFace?> _loaded = new(null);

    internal CollectionFont(string? path, ReadOnlyMemory<byte> bytes, int faceIndex, FontInfo info)
    {
        Path = path;
        _bytes = bytes;
        FaceIndex = faceIndex;
        Info = info;
        FontNames names = info.Names;
        Family = names.TypographicFamily ?? names.Family ?? names.FullName ?? names.PostScriptName ?? "";
        // Old fonts count the weight from 1 to 9.
        Weight = info.Style.WeightClass is > 0 and < 10 ? info.Style.WeightClass * 100 : info.Style.WeightClass;
    }

    /// <summary>The family the face belongs to, over all its styles.</summary>
    public string Family { get; }

    /// <summary>The file the face is in, or null for one given as bytes.</summary>
    public string? Path { get; }

    /// <summary>The face's place in its file.</summary>
    public int FaceIndex { get; }

    /// <summary>What the face says about itself.</summary>
    public FontInfo Info { get; }

    internal int Weight { get; }

    internal bool IsSlanted => Info.Style.IsItalic || Info.Style.IsOblique;

    /// <summary>Loads the face. While one is in use, every call gives the same.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The face.</returns>
    /// <exception cref="FileFormatException">The font is damaged, of an unsupported kind or past a limit.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    public FontFace Load(CancellationToken cancellationToken = default)
    {
        if (_loaded.TryGetTarget(out FontFace? face))
        {
            return face;
        }

        ReadOnlyMemory<byte> bytes = Path is null ? _bytes : File.ReadAllBytes(Path);
        FontFile file = FontFile.Read(bytes, cancellationToken: cancellationToken);
        face =
            FaceIndex < file.Faces.Count
                ? file.Faces[FaceIndex]
                : throw new MalformedFileException($"The font file has changed: it no longer has a face {FaceIndex}.");
        lock (_loaded)
        {
            // Another thread may have loaded it meanwhile.
            if (_loaded.TryGetTarget(out FontFace? first))
            {
                return first;
            }

            _loaded.SetTarget(face);
            return face;
        }
    }

    internal FontAxis? Axis(string tag) => Info.Axes.FirstOrDefault(axis => axis.Tag == tag);

    /// <inheritdoc/>
    public override string ToString() => Info.Names.FullName ?? Family;
}
