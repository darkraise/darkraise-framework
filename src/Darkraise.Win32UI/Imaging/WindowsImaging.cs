using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Text;

namespace Darkraise.Win32UI.Imaging;

/// <summary>The Windows backends, one per process, and the option that selects them.</summary>
public static class WindowsImaging
{
    private static readonly Lazy<WindowsImageCodecs> LazyCodecs = new(() => new WindowsImageCodecs());

    private static readonly Lazy<DirectWriteTextBackend> LazyText = new(() => new DirectWriteTextBackend());

    private static readonly Lazy<WindowsFontCatalog> LazyFonts = new(() => new WindowsFontCatalog());

    /// <summary>The process-wide WIC codec backend.</summary>
    public static IImageCodecBackend Codecs => LazyCodecs.Value;

    /// <summary>The process-wide DirectWrite text backend.</summary>
    public static ITextBackend Text => LazyText.Value;

    /// <summary>The process-wide DirectWrite font catalog.</summary>
    public static IFontCatalog Fonts => LazyFonts.Value;

    /// <summary>
    /// Fills every backend the host left null with the Windows one, and adds the WIC codecs to the host's registry (or
    /// the default one) behind its own codecs.
    /// </summary>
    public static EngineOptions UseWindowsImaging(this EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            Codecs = (options.Codecs ?? Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault()).ToBuilder().AddWindowsCodecs().Build(),
            SystemCodecs = options.SystemCodecs ?? Codecs,
            Text = options.Text ?? Text,
            Fonts = options.Fonts ?? Fonts,
        };
    }
}
