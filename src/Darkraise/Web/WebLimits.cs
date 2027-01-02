using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting;

namespace Darkraise.Web;

/// <summary>The caps a <see cref="WebPage"/> works under. Reaching one is never an exception: it is reported.</summary>
public sealed class WebLimits
{
    /// <summary>
    /// The deepest element laid out, the root element at depth 1: content deeper than this is not laid out. Fixed,
    /// because layout's recursion is sized for it.
    /// </summary>
    public const int MaxTreeDepth = LayoutLimits.MaxTreeDepth;

    /// <summary>
    /// The most pixels a radial or conic gradient is rasterized at; a larger one is rasterized smaller and scaled up.
    /// </summary>
    public const int MaxGradientPixels = GradientRasterizer.MaxPixels;

    private int _maxBoxLayouts = LayoutLimits.MaxBoxLayouts;
    private TimeSpan _layoutTimeout = TimeSpan.FromSeconds(2);
    private TimeSpan _sheetTimeout = TimeSpan.FromSeconds(3);
    private long _memoryBudget = 1024L * 1024 * 1024;
    private long _diskBudget = 1024L * 1024 * 1024;
    private int _maxResourceBytes = 256 * 1024 * 1024;
    private int _maxFontBytes = 16 * 1024 * 1024;
    private long _fontMemoryBudget = 128L * 1024 * 1024;
    private long _maxImagePixels = 64 * 1024 * 1024;
    private long _imageMemoryBudget = 512L * 1024 * 1024;
    private long _maxAnimationBytes = 256L * 1024 * 1024;
    private ScriptLimits _scripts = ScriptLimits.Default;
    private TimeSpan? _loadingTaskTimeout;
    private int _maxScriptRequests = 64;
    private TimeSpan _scriptRequestTimeout = TimeSpan.FromMinutes(30);

    /// <summary>The default caps.</summary>
    public static WebLimits Default { get; } = new();

    /// <summary>Gets the caps the page's scripts are held to. Defaults to <see cref="ScriptLimits.Default"/>.</summary>
    /// <exception cref="ArgumentNullException">When set to null.</exception>
    public ScriptLimits Scripts
    {
        get => _scripts;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _scripts = value;
        }
    }

    /// <summary>
    /// Gets how long a task of the scripts may run before anybody used the page, in place of
    /// <see cref="ScriptLimits.TaskTimeout"/>, where scripts of a megabyte start whole applications. It holds until the first
    /// click or key press, one such task was ended or the scripts ran for five times as long in all, and for a frame no longer
    /// than it and the page of the window load. Defaults to three
    /// times <see cref="ScriptLimits.TaskTimeout"/>: 3 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to zero or less.</exception>
    public TimeSpan LoadingTaskTimeout
    {
        get => _loadingTaskTimeout ?? 3 * _scripts.TaskTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _loadingTaskTimeout = value;
        }
    }

    /// <summary>
    /// Gets the box layouts one pass may make before flex and grid layout stop measuring their items (nested
    /// containers measure their items before placing them). Defaults to 500,000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxBoxLayouts
    {
        get => _maxBoxLayouts;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxBoxLayouts = value;
        }
    }

    /// <summary>
    /// Gets the longest a pass of style and layout, or of painting, may take: one that takes longer is ended, and the page
    /// stops updating. What it showed before stands; ended before it showed anything, a page shows a part of itself, which
    /// takes at most half as long again to lay out. Defaults to 2 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to zero or less.</exception>
    public TimeSpan LayoutTimeout
    {
        get => _layoutTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _layoutTimeout = value;
        }
    }

    /// <summary>
    /// Gets how long a page of the web waits, from when its document has arrived, for the style sheets that its head names: it
    /// is shown then without those that are missing, and restyled when they come. Defaults to 3 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below zero.</exception>
    public TimeSpan SheetTimeout
    {
        get => _sheetTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            _sheetTimeout = value;
        }
    }

    /// <summary>
    /// Gets the most bytes that the page of the window and its frames may hold together: the pixels and the files of their
    /// images that are not on the disk, what arrives for them, their fonts and style sheets, layouts and display lists, and what their scripts hold. Each kind has its own limit
    /// beside this one. Images give way first, those that are not drawn before the others; then layouts are cut short, and only
    /// scripts, fonts and style sheets that need all of it on their own stop the scripts. Defaults to 1 GiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long MemoryBudget
    {
        get => _memoryBudget;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _memoryBudget = value;
        }
    }

    /// <summary>
    /// Gets the most bytes that the page of the window and its frames may hold together on the disk, in
    /// <see cref="WebPageOptions.TemporaryFolder"/>: the images and fonts of web servers that are larger than a mebibyte, while the
    /// page uses them. All frames have at most a quarter of it. When it is full, files that nothing waits for go, and a file that still
    /// has no room stays in memory and counts to <see cref="MemoryBudget"/>; with 0 all do. Defaults to 1 GiB, room for four files of
    /// the largest size.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below zero.</exception>
    public long DiskBudget
    {
        get => _diskBudget;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _diskBudget = value;
        }
    }

    /// <summary>
    /// Gets the most bytes read for one file or <c>data:</c> URI, the page itself included. Defaults to 256 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxResourceBytes
    {
        get => _maxResourceBytes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxResourceBytes = value;
        }
    }

    /// <summary>
    /// Gets the most bytes of one font file that a page names; a larger one is not shown. Unpacked it may be three times as
    /// large. Defaults to 16 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxFontBytes
    {
        get => _maxFontBytes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxFontBytes = value;
        }
    }

    /// <summary>
    /// Gets the most bytes that the fonts of a page may hold together; the text of one that does not fit is shown in the next
    /// font. Defaults to 128 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long FontMemoryBudget
    {
        get => _fontMemoryBudget;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _fontMemoryBudget = value;
        }
    }

    /// <summary>
    /// Gets the most pixels an image may have to be decoded (8-bit BGRA, 4 bytes each); a larger one is laid out at its
    /// size and drawn empty. Defaults to 64 Mi pixels (256 MiB).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long MaxImagePixels
    {
        get => _maxImagePixels;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxImagePixels = value;
        }
    }

    /// <summary>
    /// Gets the most bytes a page's decoded images may hold, with each decode's full size reserved before it starts.
    /// Images not drawn in the latest frame give way first; an image that still does not fit is drawn empty. Defaults
    /// to 512 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long ImageMemoryBudget
    {
        get => _imageMemoryBudget;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _imageMemoryBudget = value;
        }
    }

    /// <summary>
    /// Gets the most bytes an animated image's frames may take; a larger animation shows its first frame. Defaults to
    /// 256 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public long MaxAnimationBytes
    {
        get => _maxAnimationBytes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxAnimationBytes = value;
        }
    }

    /// <summary>Gets how many requests of a page's scripts run at once; the others wait for them. Defaults to 64.</summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxScriptRequests
    {
        get => _maxScriptRequests;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxScriptRequests = value;
        }
    }

    /// <summary>
    /// Gets how long a request of a page's scripts may take with its answer, unless a script goes on reading that as a
    /// stream. Defaults to 30 minutes.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to zero or less.</exception>
    public TimeSpan ScriptRequestTimeout
    {
        get => _scriptRequestTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _scriptRequestTimeout = value;
        }
    }

    // How long a request of a script goes on that is to outlive its page, once the page is gone or its scripts were stopped.
    internal TimeSpan LastRequestTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
