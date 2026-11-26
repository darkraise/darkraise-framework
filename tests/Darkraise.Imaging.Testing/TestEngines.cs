using CodecRegistry = Darkraise.Imaging.Codecs.CodecRegistry;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// Engines for tests. Portable by default: text goes through <see cref="FakeTextBackend"/>, fonts through
/// <see cref="FakeFontCatalog"/>, codecs through the default registry, so JPEG, TIFF and GIF are unavailable. A Windows test
/// assembly swaps in the real backends and a registry holding the Windows
/// codecs through <see cref="Use"/>, normally from a module initializer.
/// </summary>
public static class TestEngines
{
    private static CodecRegistry? s_registry;
    private static ITextBackend s_text = FakeTextBackend.Instance;
    private static IFontCatalog s_fonts = FakeFontCatalog.Instance;

    public static void Use(CodecRegistry registry, ITextBackend text, IFontCatalog fonts)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(fonts);
        s_registry = registry;
        s_text = text;
        s_fonts = fonts;
    }

    /// <summary>The registered codec registry, or the default one when the host registered none.</summary>
    public static CodecRegistry Registry => s_registry ?? CodecRegistry.CreateDefault();

    public static ITextBackend Text => s_text;

    public static IFontCatalog Fonts => s_fonts;

    public static EngineRuntime Create(EngineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return EngineRuntime.Create(
            options with
            {
                Codecs = options.Codecs ?? Registry,
                Text = options.Text ?? s_text,
                Fonts = options.Fonts ?? s_fonts,
            }
        );
    }
}
