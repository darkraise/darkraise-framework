using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

namespace Darkraise.Web.Command;

// Measures text with the font files of some folders: a family by its name, a generic one by the first of its usual fonts that
// is there, any other by the first font. One font sets a whole run; there is no fallback for a character it lacks.
internal sealed class FontFolderTextMeasurer : ITextMeasurer
{
    private const int MaxFiles = 4096;

    private static readonly string[] SystemFolders =
        OperatingSystem.IsWindows() ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts)]
        : OperatingSystem.IsMacOS() ? ["/System/Library/Fonts", "/Library/Fonts"]
        :
        [
            "/usr/share/fonts",
            "/usr/local/share/fonts",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/fonts"),
        ];

    private static readonly string[] Sans = ["Arial", "Liberation Sans", "Helvetica", "DejaVu Sans", "Noto Sans", "FreeSans"];
    private static readonly string[] Serif =
    [
        "Times New Roman",
        "Liberation Serif",
        "Times",
        "DejaVu Serif",
        "Noto Serif",
        "FreeSerif",
    ];
    private static readonly string[] Mono =
    [
        "Consolas",
        "Liberation Mono",
        "Menlo",
        "DejaVu Sans Mono",
        "Noto Sans Mono",
        "FreeMono",
    ];

    private readonly List<Face> _faces;
    private readonly ILookup<string, Face> _families;
    private readonly List<(FontFileTextMeasurer Measurer, FontHandle Font)> _fonts = [];
    private readonly Dictionary<FontQuery, FontHandle> _handles = [];

    private FontFolderTextMeasurer(List<Face> faces)
    {
        _faces = faces;
        _families = faces.ToLookup(face => face.Family, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Face(string path, int index, FontInfo info)
    {
        private FontFileTextMeasurer? _measurer;

        internal string Family { get; } = info.Names.TypographicFamily ?? info.Names.Family ?? "";

        internal int Weight { get; } = info.Style.WeightClass;

        internal bool IsSlanted { get; } = info.Style.IsItalic || info.Style.IsOblique;

        internal FontFileTextMeasurer? Measurer => _measurer ??= Read(path, index);

        private static FontFileTextMeasurer? Read(string path, int index)
        {
            try
            {
                return new FontFileTextMeasurer(FontFile.Read(File.ReadAllBytes(path)).Faces[index]);
            }
            catch (Exception e) when (IsUnreadable(e))
            {
                return null;
            }
        }
    }

    // Null when the folder, or every folder of the system's, has no font that can be read.
    internal static FontFolderTextMeasurer? Open(string? folder)
    {
        var faces = new List<Face>();
        foreach (string file in (folder is null ? SystemFolders : [folder]).SelectMany(FilesOf).Take(MaxFiles))
        {
            try
            {
                using IByteSource source = ByteSource.FromFile(file);
                IReadOnlyList<FontInfo> found = FontFile.ReadInfoAsync(source).GetAwaiter().GetResult();
                for (int i = 0; i < found.Count; i++)
                    faces.Add(new Face(file, i, found[i]));
            }
            catch (Exception e) when (IsUnreadable(e)) { }
        }
        return faces.Exists(face => face.Measurer is not null) ? new FontFolderTextMeasurer(faces) : null;
    }

    public FontHandle ResolveFont(FontQuery query)
    {
        if (!_handles.TryGetValue(query, out FontHandle handle))
        {
            FontFileTextMeasurer measurer = Candidates(query.Families)
                .Select(faces => Best(faces, query))
                .First(found => found is not null)!;
            _fonts.Add((measurer, measurer.ResolveFont(query)));
            _handles[query] = handle = new FontHandle(_fonts.Count - 1);
        }
        return handle;
    }

    public FontLineMetrics GetMetrics(FontHandle font)
    {
        (FontFileTextMeasurer measurer, FontHandle own) = _fonts[font.Value];
        return measurer.GetMetrics(own);
    }

    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
    {
        (FontFileTextMeasurer measurer, FontHandle own) = _fonts[font.Value];
        measurer.MeasureRun(own, text, caretOffsets, out metrics);
    }

    public void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        (ITextMeasurer measurer, FontHandle own) = _fonts[font.Value];
        measurer.MeasureRun(own, text, context, caretOffsets, out metrics);
    }

    bool ITextMeasurer.ShapesVertically => true;

    public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink)
    {
        (FontFileTextMeasurer measurer, FontHandle own) = _fonts[font.Value];
        return measurer.TryWriteOutline(own, text, advances, sink);
    }

    private static List<string> FilesOf(string folder)
    {
        try
        {
            var search = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            List<string> files =
            [
                .. Directory
                    .EnumerateFiles(folder, "*", search)
                    .Where(file =>
                        Path.GetExtension(file).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc" or ".woff" or ".woff2"
                    )
                    .Take(MaxFiles),
            ];
            files.Sort(StringComparer.Ordinal);
            return files;
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return [];
        }
    }

    private static bool IsUnreadable(Exception e) =>
        e is IOException or UnauthorizedAccessException or FileFormatException or ArgumentException;

    private IEnumerable<IEnumerable<Face>> Candidates(IReadOnlyList<string> families)
    {
        foreach (string family in families)
        {
            string[] usual = family switch
            {
                "serif" or "ui-serif" => Serif,
                "monospace" or "ui-monospace" => Mono,
                "sans-serif" or "system-ui" or "ui-sans-serif" or "cursive" or "fantasy" => Sans,
                _ => [family],
            };
            foreach (string name in usual)
                yield return _families[name];
        }
        foreach (string name in Serif)
            yield return _families[name];
        yield return _faces;
    }

    private static FontFileTextMeasurer? Best(IEnumerable<Face> faces, FontQuery query) =>
        faces
            .OrderBy(face => face.IsSlanted != (query.Slant != FontSlant.Normal))
            .ThenBy(face => Math.Abs(face.Weight - query.Weight))
            .Select(face => face.Measurer)
            .FirstOrDefault(measurer => measurer is not null);
}
