using System.Globalization;
using System.Text;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.Kindle.Ion;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>The pictures, fonts and sounds of a KFX file, which its parts name by texts.</summary>
internal sealed class KfxFiles
{
    private readonly KfxContainer _container;
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<int, BookResource> _byFile = [];
    private readonly Dictionary<string, int> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<int, BookResource> _byResource = [];

    internal KfxFiles(KfxContainer container)
    {
        _container = container;
        foreach (int file in container.Files)
        {
            if (container.NameOf(file) is { } name)
                _byName.TryAdd(name, file);
        }

        foreach ((int name, IonValue value) in container.All(ExternalResource))
        {
            if (value[Format].Symbol == PdfFormat)
                throw KindleBook.PagesOfPdf();
            if (Find(value, start => IdentifyMedia(start, value[MediaType].Text)) is { } resource)
                _byResource.TryAdd(value[ResourceName].Symbol ?? name, resource);
        }

        var styles = new StringBuilder();
        foreach ((_, IonValue value) in container.All(Font))
        {
            if (
                KfxStyle.FamiliesOf(value[FontFamily].Text?.Replace(',', ' ')) is not { } family
                || Find(value, IdentifyFont) is not { } resource
            )
                continue;
            styles.Append(CultureInfo.InvariantCulture, $"@font-face {{ font-family: {family}; src: url({resource.Path});");
            foreach ((string property, int field) in new[] { ("font-style", FontStyle), ("font-weight", FontWeight) })
            {
                if (KfxStyle.WordOf(property, value[field].Symbol) is { } word)
                    styles.Append(CultureInfo.InvariantCulture, $" {property}: {word};");
            }

            styles.Append(" }\n");
        }

        Styles = styles.ToString();
    }

    /// <summary>The rules that name the fonts, for a style sheet beside their folder.</summary>
    internal string Styles { get; }

    internal IEnumerable<BookResource> Resources => _byFile.Values;

    /// <summary>The picture or the sound of a name; null when it is not in the file.</summary>
    internal BookResource? Find(int name) => _byResource.GetValueOrDefault(name);

    /// <summary>The picture whose name is told as text.</summary>
    internal BookResource? FindPicture(string? name) =>
        name is null
            ? null
            : _byResource
                .Where(one => _container.NameOf(one.Key) == name && MediaTypes.IsImage(one.Value.MediaType))
                .Select(one => one.Value)
                .FirstOrDefault();

    internal byte[]? Read(string path) => _byPath.TryGetValue(path, out int file) ? _container.ReadFile(file) : null;

    private BookResource? Find(IonValue owner, Func<byte[], (string Name, string Extension, string Type)?> identify)
    {
        if (owner[Location].Text is not { } location || !_byName.TryGetValue(location, out int file))
            return null;
        if (_byFile.TryGetValue(file, out BookResource? known))
            return known;
        if (identify(_container.StartOf(file)) is not { } kind)
            return null;
        string path = string.Create(CultureInfo.InvariantCulture, $"{kind.Name}{_byFile.Count + 1:0000}.{kind.Extension}");
        var resource = new BookResource(path, kind.Type);
        _byFile.Add(file, resource);
        _byPath.Add(path, file);
        return resource;
    }

    private static (string Name, string Extension, string Type)? IdentifyMedia(byte[] start, string? told)
    {
        if (MediaTypes.ImageOf(start) is { } image)
            return ("images/image", image["image/".Length..].Replace("jpeg", "jpg", StringComparison.Ordinal), image);
        return start switch
        {
            [(byte)'B', (byte)'M', ..] => ("images/image", "bmp", "image/bmp"),
            [(byte)'I', (byte)'I', 0xBC, ..] => ("images/image", "jxr", "image/jxr"),
            [(byte)'I', (byte)'D', (byte)'3', ..] => ("media/audio", "mp3", "audio/mpeg"),
            [0xFF, >= 0xE0, ..] => ("media/audio", "mp3", "audio/mpeg"),
            [_, _, _, _, (byte)'f', (byte)'t', (byte)'y', (byte)'p', ..] => told?.StartsWith("audio/", StringComparison.Ordinal)
            == true
                ? ("media/audio", "m4a", "audio/mp4")
                : ("media/video", "mp4", "video/mp4"),
            _ => null,
        };
    }

    private static (string Name, string Extension, string Type)? IdentifyFont(byte[] start) =>
        start switch
        {
            [(byte)'O', (byte)'T', (byte)'T', (byte)'O', ..] => ("fonts/font", "otf", "font/otf"),
            [0, 1, 0, 0, ..] or [(byte)'t', (byte)'r', (byte)'u', (byte)'e', ..] => ("fonts/font", "ttf", "font/ttf"),
            [(byte)'w', (byte)'O', (byte)'F', (byte)'F', ..] => ("fonts/font", "woff", "font/woff"),
            [(byte)'w', (byte)'O', (byte)'F', (byte)'2', ..] => ("fonts/font", "woff2", "font/woff2"),
            _ => null,
        };
}
