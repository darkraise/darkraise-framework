namespace Darkraise.Imaging.Windows;

/// <summary>The Windows backends, one per process, and the option that selects them.</summary>
public static class WindowsImaging
{
    private static readonly Lazy<WindowsImageCodecs> LazyCodecs = new(() => new WindowsImageCodecs());

    private static readonly Lazy<DirectWriteTextBackend> LazyText = new(() => new DirectWriteTextBackend());

    private static readonly Lazy<WindowsFontCatalog> LazyFonts = new(() => new WindowsFontCatalog());

    /// <summary>The process-wide WIC codec backend.</summary>
    public static Formats.IImageCodecBackend Codecs => LazyCodecs.Value;

    /// <summary>The process-wide DirectWrite text backend.</summary>
    public static Text.ITextBackend Text => LazyText.Value;

    /// <summary>The process-wide DirectWrite font catalog.</summary>
    public static Text.IFontCatalog Fonts => LazyFonts.Value;

    /// <summary>Fills every backend the host left null with the Windows one.</summary>
    public static EngineOptions UseWindowsImaging(this EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            SystemCodecs = options.SystemCodecs ?? Codecs,
            Text = options.Text ?? Text,
            Fonts = options.Fonts ?? Fonts,
        };
    }
}
