using Darkraise.Imaging.Windows;

namespace Darkraise.Imaging.Testing;

/// <summary>Engines for tests: every backend the test did not set is the Windows one.</summary>
public static class TestEngines
{
    public static Formats.IImageCodecBackend Codecs => WindowsImaging.Codecs;

    public static Text.ITextBackend Text => WindowsImaging.Text;

    public static EngineRuntime Create(EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EngineRuntime.Create(options.UseWindowsImaging());
    }
}
