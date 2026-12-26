using System.Globalization;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>An installed Tesseract, version 5.2 or later, as an engine: for languages Windows has no recognition for.</summary>
/// <remarks>
/// <para>
/// Nothing of Tesseract comes with this library. It is taken from the folder given or, without one, from where its
/// installer wrote that it is, or from <c>Tesseract-OCR</c> among the program files. Its library runs inside this process,
/// so name only a folder you trust, and never one from a document. It stays loaded until the process ends.
/// </para>
/// <para>
/// The first call reads the language's data, which takes a moment; keep the engine. It reads one picture at a time, and
/// other threads wait for their turn. A cancelled call returns at once, while Tesseract stops at its next word; a call
/// that follows waits until it has.
/// </para>
/// </remarks>
public sealed class TesseractOcrEngine : IOcrEngine, IDisposable
{
    // Tesseract wants text as high as on paper scanned at 300 dots an inch, which is about three times a screen's, and
    // some space around it.
    private const double BestScale = 3;
    private const double MostPixels = 20_000_000;
    private const int Margin = 10;

    private const int OneLine = 7;
    private const int SparseText = 11;
    private const int OneLineHeight = 50;

    private readonly string? _folder;
    private readonly Func<string, TesseractLibrary> _load;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private TesseractLibrary.Session? _session;
    private volatile bool _disposed;

    /// <summary>An engine for one language. Tesseract is looked for when the first picture is read.</summary>
    /// <param name="language">The name of the language's data, such as <c>eng</c>, <c>jpn</c> or <c>chi_sim</c>.</param>
    /// <param name="folder">The full path of Tesseract's folder; null looks where it is usually installed.</param>
    public TesseractOcrEngine(string language = "eng", string? folder = null)
        : this(language, folder, TesseractLibrary.Load) { }

    internal TesseractOcrEngine(string language, string? folder, Func<string, TesseractLibrary> load)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        Language = language;
        _folder = folder;
        _load = load;
    }

    /// <summary>The name of the language's data.</summary>
    public string Language { get; }

    /// <summary>The names of the languages an installed Tesseract has data for.</summary>
    /// <param name="folder">The full path of its folder; null looks where it is usually installed.</param>
    /// <exception cref="AutomationException">Tesseract is not there.</exception>
    public static IReadOnlyList<string> GetInstalledLanguages(string? folder = null) =>
        TesseractInstallation.Find(folder).Languages;

    /// <inheritdoc/>
    /// <remarks>
    /// One scale, because Tesseract is slow: three times the size, and less for a picture larger than about 1700 by 1200.
    /// </remarks>
    public IReadOnlyList<double> AutomaticScales(int width, int height) =>
        [Math.Clamp(Math.Round(Math.Sqrt(MostPixels / Math.Max(1, (double)width * height)), 1), 1, BestScale)];

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="scale"/> is negative or above 10.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The engine was disposed.</exception>
    public OcrWord[] Recognize(ImageData image, double scale, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        OcrPicture.Check(image, scale);
        cancellationToken.ThrowIfCancellationRequested();

        var used = scale == 0 ? AutomaticScales(image.Width, image.Height)[0] : scale;
        var whole = new AutoRect(0, 0, image.Width, image.Height);
        var picture = OcrPicture.Create(image, whole, used, new SizeI(Margin, Margin), cancellationToken);
        var gray = picture.ToGray();
        var pageMode = image.Height < OneLineHeight ? OneLine : SparseText;

        _turn.Wait(cancellationToken);
        // Aside, because finding the lines of a page cannot be interrupted.
        var reading = Task.Factory.StartNew(
            () =>
            {
                try
                {
                    ObjectDisposedException.ThrowIf(_disposed, this);
                    _session ??= Open();
                    return _session.Read(gray, picture.Width, picture.Height, pageMode, cancellationToken);
                }
                finally
                {
                    _turn.Release();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );
        // A caller that was cancelled is gone when the reading ends with that, or fails, and nobody else looks at it.
        _ = reading.ContinueWith(
            static ended => _ = ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        var table = reading.WaitAsync(cancellationToken).GetAwaiter().GetResult();

        // Written without spaces, and Tesseract often splits its words.
        var spaceless =
            Language.StartsWith("chi", StringComparison.Ordinal) || Language.StartsWith("jpn", StringComparison.Ordinal);
        return OcrWord.Join(Parse(table, picture), used, spaceless ? "" : " ");
    }

    /// <summary>Gives the language's data back, once a reading that still runs has ended.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_turn.Wait(0))
            Close();
        else
            _ = Task.Run(() =>
            {
                _turn.Wait();
                Close();
            });

        void Close()
        {
            _session?.Dispose();
            _session = null;
            _turn.Release();
        }
    }

    private TesseractLibrary.Session Open()
    {
        var installation = TesseractInstallation.Find(_folder);
        var data = installation.DataFileOf(Language);
        return new TesseractLibrary.Session(_load(installation.LibraryFile), Language, data);
    }

    // Tab-separated: level, page, block, paragraph, line, word, left, top, width, height, confidence, text. Level 5 is a word.
    private static List<List<OcrTiles.Word>> Parse(string table, OcrPicture picture)
    {
        var lines = new List<List<OcrTiles.Word>>();
        var current = "";
        foreach (var row in table.Split('\n'))
        {
            var cells = row.TrimEnd('\r').Split('\t');
            if (cells.Length < 12 || cells[0] != "5" || string.IsNullOrWhiteSpace(cells[11]))
                continue;
            var line = string.Join('.', cells[1..5]);
            if (line != current)
                lines.Add([]);
            current = line;
            var (left, top) = (Number(cells[6]), Number(cells[7]));
            var place = picture.ToImage(left, top, left + Number(cells[8]), top + Number(cells[9]));
            lines[^1].Add(new OcrTiles.Word(cells[11].Trim(), place));
        }
        return lines;

        static int Number(string cell) => int.Parse(cell, CultureInfo.InvariantCulture);
    }
}
