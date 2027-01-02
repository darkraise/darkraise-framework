using Darkraise.Css;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>What a <see cref="WebPage"/> measures text with, where it reads files from, and the environment it shows in.</summary>
public sealed class WebPageOptions
{
    /// <summary>Gets the text measurer; used on the owner thread only.</summary>
    public required ITextMeasurer TextMeasurer { get; init; }

    /// <summary>Gets the line breaker. Defaults to <see cref="SimpleLineBreaker.Instance"/>.</summary>
    public ILineBreaker LineBreaker { get; init; } = SimpleLineBreaker.Instance;

    /// <summary>
    /// Gets the loader of the page's files. Defaults to one that reads local files and <c>data:</c> URIs and refuses
    /// network and device paths, files on network drives and links to them.
    /// </summary>
    public IResourceLoader ResourceLoader { get; init; } = LocalResourceLoader.Instance;

    /// <summary>
    /// Gets what the page reaches web servers through. Defaults to null: the page has no network, and a web address is
    /// reported and never asked for. With one, the page loads http and https addresses and what they refer to; a page of a
    /// web server then reads no local file.
    /// </summary>
    public IPageNetwork? Network { get; init; }

    /// <summary>
    /// Gets where web pages keep what their scripts give <c>localStorage</c>: one object for all pages of a program. Defaults to
    /// null: it lasts as long as the <see cref="WebPage"/>, as that of local files always does.
    /// </summary>
    public WebStorage? Storage { get; init; }

    /// <summary>
    /// Gets the full path of the folder for the large images and fonts of web pages while a page uses them
    /// (<see cref="WebLimits.DiskBudget"/>); it is made when it is not there. Its files are deleted when the page lets go of them, also
    /// when the program breaks off; only a computer that does can leave some, named <c>darkraise-page-….tmp</c>. Only the user
    /// should be allowed to read it. Defaults to null: the system's temporary folder. A folder that takes no file is no error: the
    /// files stay in memory.
    /// </summary>
    public string? TemporaryFolder { get; init; }

    /// <summary>
    /// Gets the environment: the viewport in CSS pixels and its device scale, both until <see cref="WebPage.SetViewport"/>
    /// gives others, the colour scheme, reduced motion and whether the pointer can hover. Defaults to
    /// <see cref="CssMedia.Default"/>.
    /// </summary>
    public CssMedia Media { get; init; } = CssMedia.Default;

    /// <summary>
    /// Gets what draws SVG images and inline <c>svg</c> elements, after the page removes their external references.
    /// Defaults to <see cref="Graphics.Svg.SvgRasterizer.Default"/>. With null, SVG is laid out and drawn empty, and reported.
    /// </summary>
    public ISvgRasterizer? SvgRasterizer { get; init; } = Graphics.Svg.SvgRasterizer.Default;

    /// <summary>
    /// Gets the host's editor for the focused text field, which also shows a select's options. Defaults to null: text
    /// arrives through <see cref="WebPage.DispatchTextInput"/> and the page's own keys, and a select opens no list.
    /// </summary>
    public IFieldEditorHost? FieldEditor { get; init; }

    /// <summary>
    /// Gets the selection highlight where the page's <c>::selection</c> sets no background (the host's theme token).
    /// Defaults to a translucent blue.
    /// </summary>
    public DisplayColor SelectionColor { get; init; } = new(0.2f, 0.56f, 1f, 0.4f);

    /// <summary>
    /// Gets whether the page's scripts and handler attributes run. Defaults to true; when false each script is reported as
    /// not run and the page is shown as its markup and style sheets make it.
    /// </summary>
    public bool RunsScripts { get; init; } = true;

    /// <summary>
    /// Gets whether the page's CSS animations and transitions run on the host's clock (<see cref="WebPage.NextWake"/> tells
    /// when the next frame is due) and raise their events. Defaults to false: a transition's change shows at once and a
    /// finite animation that fills forwards shows its end, so a frame does not depend on when it is drawn, as a capture
    /// needs. <see cref="WebPage.PrefersReducedMotion"/> has the same effect.
    /// </summary>
    public bool RunsAnimations { get; init; }

    /// <summary>
    /// Gets whether the fonts that a page brings along (<c>@font-face</c>, <c>FontFace</c>) are read and its text is set in
    /// them. Defaults to true; when false such text is in the next font of its list.
    /// </summary>
    public bool LoadsFonts { get; init; } = true;

    // Another browser's rounding of the lines of page fonts, for a comparison with it.
    internal Func<FontLineMetrics, FontLineMetrics>? PageFontLines { get; init; }

    // And of the size their characters' widths are measured at.
    internal Func<float, float>? PageFontSize { get; init; }

    // What the slow ones of a page's own glyphs may take together until their fonts are shown no longer.
    internal TimeSpan MostSlowGlyphs { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets the caps. Defaults to <see cref="WebLimits.Default"/>.</summary>
    public WebLimits Limits { get; init; } = WebLimits.Default;

    // Whether an exception that is no script's stops the scripts instead of reaching the host; null for the process's default.
    internal bool? ContainsScriptFaults { get; init; }

    // Whether a page without scripts of its own has an engine too, for a host that evaluates one in it.
    internal bool KeepsScriptEngine { get; init; }

    // The time of day that scripts see; null for the computer's.
    internal Func<DateTimeOffset>? WallClock { get; init; }

    // Makes what Math.random gives in each document for it; null for numbers that nobody can know before.
    internal Func<Func<double>>? RandomNumbers { get; init; }

    // What receives the scripts' console messages, for tests; null drops them.
    internal Action<Darkraise.Scripting.ScriptConsoleLevel, string>? ScriptConsole { get; init; }
}
