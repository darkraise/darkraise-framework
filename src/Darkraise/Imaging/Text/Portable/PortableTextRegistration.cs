using Darkraise.Text.FontCollections;

namespace Darkraise.Imaging.Text.Portable;

/// <summary>The option that sets text without the operating system.</summary>
public static class PortableTextRegistration
{
    /// <summary>
    /// Sets the text backend and the font list the host left null to the portable ones. After <c>UseWindowsImaging()</c> it
    /// changes nothing.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="fonts">The fonts, or null for the system's, which are looked for when first needed.</param>
    /// <returns>The options with both.</returns>
    public static EngineOptions UsePortableText(this EngineOptions options, FontCollection? fonts = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            Text = options.Text ?? new PortableTextBackend(fonts),
            Fonts = options.Fonts ?? new PortableFontCatalog(fonts),
        };
    }
}
