using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;

namespace Darkraise.Web.Command;

// Measures text with the font files of some folders: a family by its name, a generic one by the first of its usual fonts that
// is there, any other by the first font. One font sets a whole run; there is no fallback for a character it lacks, but one of
// Chinese, Japanese or Korean is as wide as in the font a browser takes for it.
internal sealed class FontFolderTextMeasurer : ITextMeasurer
{
    private const int MaxFiles = 4096;
    private const int UnitsOfAsianFonts = 1000;
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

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
    private readonly List<(FontFileTextMeasurer Measurer, FontHandle Font, FontHandle Cut)> _fonts = [];
    private readonly List<(string Family, FontQuery Asked)> _names = [];
    private readonly Dictionary<FontQuery, FontHandle> _handles = [];
    private readonly Dictionary<(string Name, float Size), FontHandle?> _installed = [];

    private FontFolderTextMeasurer(List<Face> faces)
    {
        _faces = faces;
        _families = faces.ToLookup(face => face.Family, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Face(string path, int index, FontInfo info)
    {
        private FontFileTextMeasurer? _measurer;

        internal string Family { get; } = info.Names.TypographicFamily ?? info.Names.Family ?? "";

        internal bool IsNamed(string name) =>
            name.Equals(info.Names.FullName, IgnoreCase) || name.Equals(info.Names.PostScriptName, IgnoreCase);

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
            Face face = Candidates(query.Families).Select(faces => Best(faces, query)).First(found => found is not null)!;
            _handles[query] = handle = Add(face.Measurer!, face, query);
        }
        return handle;
    }

    private FontHandle Add(FontFileTextMeasurer measurer, Face face, FontQuery query)
    {
        // FreeType, which Chrome measures with on Linux, cuts a size to 1/64 px.
        FontHandle cut = measurer.ResolveFont(
            new FontQuery(query.Families, MathF.Floor(query.Size * 64) / 64, query.Weight, query.Slant)
        );
        _fonts.Add((measurer, measurer.ResolveFont(query), cut));
        _names.Add((face.Family, query));
        return new FontHandle(_fonts.Count - 1);
    }

    public bool HasCharacter(string family, int codePoint) => _families.Contains(family);

    public FontHandle? ResolveInstalled(string name, float size)
    {
        if (!_installed.TryGetValue((name, size), out FontHandle? handle))
        {
            handle = _faces.Find(face => face.IsNamed(name)) is { Measurer: { } measurer } found
                ? Add(measurer, found, new FontQuery([found.Family], size))
                : null;
            _installed[(name, size)] = handle;
        }
        return handle;
    }

    // The family that sets a font's text, and what the page asked for.
    internal (string Family, FontQuery Asked) NameOf(FontHandle font) => _names[font.Value];

    public FontLineMetrics GetMetrics(FontHandle font)
    {
        (FontFileTextMeasurer measurer, FontHandle own, _) = _fonts[font.Value];
        return measurer.GetMetrics(own);
    }

    public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics) =>
        MeasureRun(font, text, null, caretOffsets, out metrics);

    public void MeasureRun(
        FontHandle font,
        ReadOnlySpan<char> text,
        TextRunContext? context,
        Span<float> caretOffsets,
        out FontLineMetrics metrics
    )
    {
        (FontFileTextMeasurer measurer, FontHandle own, FontHandle cut) = _fonts[font.Value];
        if (context is { IsUpright: true })
        {
            measurer.MeasureRun(own, text, context, caretOffsets, out metrics);
            return;
        }
        measurer.MeasureRun(cut, text, context, caretOffsets, out _);
        metrics = measurer.GetMetrics(own);
        float size = MathF.Floor(_names[font.Value].Asked.Size * 64);
        float before = 0;
        double x = 0;
        for (int i = 0; i < text.Length; i++)
        {
            (float advance, before) = (caretOffsets[i + 1] - before, caretOffsets[i + 1]);
            x += IsFullWidth(text[i])
                ? AsFreeType(size / 64, size, UnitsOfAsianFonts)
                : AsFreeType(advance, size, measurer.UnitsPerEm);
            caretOffsets[i + 1] = (float)x;
        }
    }

    // FreeType scales by a factor of 16 binary places and cuts the advance to as many: 16 px of 1,000 units are 16.00003 px, and
    // 12.8 px are 12.796875 px. Layout rounds a whole number of 1/64 px up, which Chrome does not do with the latter.
    private static double AsFreeType(float advance, float size, int unitsPerEm)
    {
        if (advance <= 0 || size <= 0)
            return advance;
        double units = Math.Round(advance * 64.0 / size * unitsPerEm);
        double scale = Math.Round(size * 65536.0 / unitsPerEm);
        return Math.Round(units * scale / 64) / 65536 - 1e-6;
    }

    private static bool IsFullWidth(char c) =>
        c
            is (>= '\u2E80' and <= '\uA4CF')
                or (>= '\uAC00' and <= '\uD7AF')
                or (>= '\uF900' and <= '\uFAFF')
                or (>= '\uFF00' and <= '\uFF60');

    bool ITextMeasurer.ShapesVertically => true;

    public bool TryWriteOutline(FontHandle font, string text, IReadOnlyList<float> advances, IGlyphOutlineSink sink) =>
        TryWriteOutline(font, text, null, advances, sink);

    public bool TryWriteOutline(
        FontHandle font,
        string text,
        TextRunContext? context,
        IReadOnlyList<float> advances,
        IGlyphOutlineSink sink
    )
    {
        (FontFileTextMeasurer measurer, FontHandle own, _) = _fonts[font.Value];
        return measurer.TryWriteOutline(own, text, context, advances, sink);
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
                // Those that a Linux system has under another name.
                _ when family.Equals("Arial", IgnoreCase) || family.Equals("Helvetica", IgnoreCase) =>
                [
                    family,
                    "Liberation Sans",
                ],
                _ when family.Equals("Times New Roman", IgnoreCase) || family.Equals("Times", IgnoreCase) =>
                [
                    family,
                    "Liberation Serif",
                ],
                _ when family.Equals("Courier New", IgnoreCase) || family.Equals("Courier", IgnoreCase) =>
                [
                    family,
                    "Liberation Mono",
                ],
                _ => [family],
            };
            foreach (string name in usual)
                yield return _families[name];
        }
        foreach (string name in Serif)
            yield return _families[name];
        yield return _faces;
    }

    private static Face? Best(IEnumerable<Face> faces, FontQuery query) =>
        faces
            .OrderBy(face => face.IsSlanted != (query.Slant != FontSlant.Normal))
            .ThenBy(face => Math.Abs(face.Weight - query.Weight))
            .FirstOrDefault(face => face.Measurer is not null);
}
