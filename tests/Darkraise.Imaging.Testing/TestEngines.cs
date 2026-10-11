using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// Engines for tests: every backend the test did not set is the one the test assembly registered through
/// <see cref="Use"/>, normally from a module initializer. This project is portable, so it cannot name the
/// Windows backends itself.
/// </summary>
public static class TestEngines
{
    private static (IImageCodecBackend Codecs, ITextBackend Text, IFontCatalog Fonts)? s_backends;

    public static void Use(IImageCodecBackend codecs, ITextBackend text, IFontCatalog fonts)
    {
        ArgumentNullException.ThrowIfNull(codecs);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(fonts);
        s_backends = (codecs, text, fonts);
    }

    private static (IImageCodecBackend Codecs, ITextBackend Text, IFontCatalog Fonts) Backends =>
        s_backends
        ?? throw new InvalidOperationException(
            "No test backends are registered: call TestEngines.Use from a module initializer of the test assembly."
        );

    public static IImageCodecBackend Codecs => Backends.Codecs;

    public static ITextBackend Text => Backends.Text;

    public static EngineRuntime Create(EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var backends = Backends;
        return EngineRuntime.Create(
            options with
            {
                SystemCodecs = options.SystemCodecs ?? backends.Codecs,
                Text = options.Text ?? backends.Text,
                Fonts = options.Fonts ?? backends.Fonts,
            }
        );
    }
}
