namespace Darkraise.Imaging.Windows;

/// <summary>The Windows backends, one per process, and the option that selects them.</summary>
public static class WindowsImaging
{
    private static readonly Lazy<WindowsImageCodecs> LazyCodecs = new(() => new WindowsImageCodecs());

    public static Formats.IImageCodecBackend Codecs => LazyCodecs.Value;

    /// <summary>Fills every backend the host left null with the Windows one.</summary>
    public static EngineOptions UseWindowsImaging(this EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with { SystemCodecs = options.SystemCodecs ?? Codecs };
    }
}
