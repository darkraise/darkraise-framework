using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Interop = Darkraise.Win32UI.Automation.Ocr.WindowsOcrInterop;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>The text recognition that is part of Windows 10 and later. It works offline and needs nothing installed.</summary>
/// <remarks>
/// <para>
/// Windows reads the languages that were added to it with their text recognition (<see cref="InstalledLanguages"/>). More
/// are added in Settings, Time &amp; language, Language &amp; region. It gives no measure of how sure it is of a word.
/// </para>
/// <para>
/// A picture Windows is too small for gets a margin. One that is larger than about 2560 by 1440 pixels once it is enlarged
/// is read in overlapping tiles, because few words on a very large picture are not found otherwise. Letters below about 12
/// pixels are not read reliably at any scale.
/// </para>
/// </remarks>
/// <param name="language">
/// The tag of the language to read, such as <c>en-US</c>; the first of the user's languages Windows can read when null.
/// </param>
public sealed class WindowsOcrEngine(string? language = null) : IOcrEngine
{
    // Windows sees nothing in a picture with a side below 40 pixels, and says so with an empty answer.
    private const int SmallestSide = 64;
    private const int SmallestMargin = 8;

    // A full HD picture is four tiles and the whole.
    private const int ReadAtOnce = 5;

    // Pixels of the enlarged picture: a full HD one at scale 2, and the most that is spent on a second look.
    private const double AutomaticPixels = 3840 * 2160;
    private const double MostPixels = 4 * AutomaticPixels;

    /// <summary>The tag given to the constructor, or null for the user's languages.</summary>
    public string? Language { get; } = language;

    /// <summary>The languages Windows can read now.</summary>
    /// <exception cref="AutomationException">This Windows has no text recognition.</exception>
    public static IReadOnlyList<OcrLanguage> InstalledLanguages => Interop.GetLanguages();

    /// <inheritdoc/>
    /// <remarks>
    /// Twice the size reads best; a picture larger than 1920 by 1080 is enlarged less, for the time it takes. After it come
    /// the two cheapest others of 1, 2 and 3: a short word that is missed at one scale is often read at the next.
    /// </remarks>
    public IReadOnlyList<double> AutomaticScales(int width, int height)
    {
        var pixels = Math.Max(1, (double)width * height);
        var best = Math.Clamp(Math.Round(Math.Sqrt(AutomaticPixels / pixels), 1), 1, 2);
        var others = new[] { 1.0, 2, 3 }.Where(s => s != best && pixels * s * s <= MostPixels);
        return [best, .. others.Take(2)];
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="scale"/> is negative or above 10.
    /// </exception>
    public OcrWord[] Recognize(ImageData image, double scale, CancellationToken cancellationToken = default)
    {
        OcrPicture.Check(image, scale);
        cancellationToken.ThrowIfCancellationRequested();

        string read;
        using (var engine = CreateEngine())
            read = Interop.LanguageOf(engine);

        var used = scale == 0 ? AutomaticScales(image.Width, image.Height)[0] : scale;
        var tiles = OcrTiles.Split(image.Width, image.Height, used);
        var lines =
            tiles.Length == 1
                ? ReadParts([new(tiles[0], used)])[0]
                : OcrTiles.Read(
                    image.Width,
                    image.Height,
                    used,
                    tiles,
                    parts => [.. ReadParts(parts).Select(l => l.SelectMany(words => words).ToList())]
                );
        return OcrWord.Join(lines, used, SpaceOf(read));

        List<List<List<OcrTiles.Word>>> ReadParts(IReadOnlyList<OcrTiles.Part> parts) =>
            [.. parts.Chunk(ReadAtOnce).SelectMany(some => ReadTogether(image, some, cancellationToken))];
    }

    // Some languages are written without spaces, and Windows answers with their characters one by one.
    internal static string SpaceOf(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
        || language.StartsWith("ja", StringComparison.OrdinalIgnoreCase)
            ? ""
            : " ";

    // The lines of each part, read side by side.
    private List<List<List<OcrTiles.Word>>> ReadTogether(
        ImageData image,
        OcrTiles.Part[] parts,
        CancellationToken cancellationToken
    )
    {
        var running = new List<(OcrPicture Picture, Interop.Recognition Recognition)>();
        try
        {
            // Enlarging takes longer than the reading.
            var pictures = new OcrPicture[parts.Length];
            Parallel.For(
                0,
                parts.Length,
                new ParallelOptions { CancellationToken = cancellationToken },
                i =>
                {
                    var (region, scale) = parts[i];
                    pictures[i] = OcrPicture.Create(image, region, scale, MarginOf(region, scale), cancellationToken);
                }
            );
            foreach (var picture in pictures)
            {
                using var bitmap = Interop.CreateBitmap(picture.Pixels, picture.Width, picture.Height);
                // A new one each time: an engine whose recognition was cancelled fails until that work would have ended.
                using var engine = CreateEngine();
                running.Add((picture, new Interop.Recognition(engine, bitmap)));
            }

            var result = new List<List<List<OcrTiles.Word>>>();
            foreach (var (picture, recognition) in running)
            {
                while (!recognition.IsDone())
                    AutomationWait.Ms(1, cancellationToken);
                var (lines, angle) = recognition.GetLines();
                result.Add([.. lines.Select(line => line.ConvertAll(word => Place(word, angle, picture)))]);
            }
            return result;
        }
        finally
        {
            foreach (var (_, recognition) in running)
                recognition.Dispose();
        }
    }

    private Interop.Reference CreateEngine()
    {
        var engine = Interop.CreateEngine(Language);
        if (engine.Pointer != 0)
            return engine;

        var installed = InstalledLanguages.Count == 0 ? "none" : string.Join(", ", InstalledLanguages.Select(l => l.Tag));
        throw new AutomationException(
            $"Windows has no text recognition for {(Language is null ? "any of your languages" : $"'{Language}'")}. "
                + $"Installed: {installed}. Add the language in Settings, Time & language, Language & region."
        );
    }

    private static SizeI MarginOf(AutoRect region, double scale)
    {
        var size = OcrPicture.SizeOf(region, scale);
        return size.Width >= SmallestSide && size.Height >= SmallestSide ? default : new(Margin(size.Width), Margin(size.Height));

        static int Margin(int side) => Math.Max(SmallestMargin, (SmallestSide - side + 1) / 2);
    }

    // Windows straightens a picture whose text it takes for tilted, and with a few words it is often a degree or two off. Its
    // rectangles belong to the straightened picture, so far from the centre they are many pixels away from the word.
    private static OcrTiles.Word Place(Interop.Word word, double angle, OcrPicture picture)
    {
        var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
        var centreX = word.Left + word.Width / 2 - picture.Width / 2.0;
        var centreY = word.Top + word.Height / 2 - picture.Height / 2.0;
        var x = centreX * cos - centreY * sin + picture.Width / 2.0;
        var y = centreX * sin + centreY * cos + picture.Height / 2.0;
        var halfWidth = (word.Width * Math.Abs(cos) + word.Height * Math.Abs(sin)) / 2;
        var halfHeight = (word.Width * Math.Abs(sin) + word.Height * Math.Abs(cos)) / 2;
        return new(word.Text, picture.ToImage(x - halfWidth, y - halfHeight, x + halfWidth, y + halfHeight));
    }
}
