// tests/Darkraise.Imaging.Editor.Tests/Ports/FontCatalogPortTests.cs
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// The font list has to come from the ENGINE's DirectWrite, not from a second factory of the app's own
/// (spec §2.1): if the picker enumerated families one way and the engine laid text out another, the
/// preview could offer a family the render then resolves differently, and the two would disagree with
/// nothing on screen saying so.
///
/// <para>No <c>SystemFontDependent</c> trait here. That one marks pixel goldens pinned to a particular
/// Windows font VERSION; naming a family is not version-sensitive, and the engine's own
/// <c>TextModelTests.GetFamiliesAsync_ReturnsNonEmpty_ContainingSegoeUi</c> already asserts Segoe UI
/// untraited on every Windows machine.</para>
/// </summary>
public sealed class FontCatalogPortTests
{
    [Fact]
    public void TheEngineCatalogue_IsNonEmpty_AndContainsAFamilyWindowsAlwaysShips()
    {
        var port = new EngineFontCatalogPort(Darkraise.Win32UI.Imaging.WindowsImaging.Fonts);

        Assert.NotEmpty(port.Families);
        Assert.Contains("Segoe UI", port.Families);
    }

    [Fact]
    public void Port_WithoutACatalog_OffersNoFamilies()
    {
        var port = new EngineFontCatalogPort(null);
        Assert.Empty(port.Families);
    }

    [Fact]
    public void TheCatalogueIsSorted_AndFreeOfBlanks()
    {
        // DirectWrite hands its collection back in its own order, which is not alphabetical. A picker
        // showing that order is unusable, so the sort belongs here rather than in each caller.
        var port = new EngineFontCatalogPort(Darkraise.Win32UI.Imaging.WindowsImaging.Fonts);

        Assert.Equal(port.Families.OrderBy(f => f, StringComparer.OrdinalIgnoreCase), port.Families);
        Assert.All(port.Families, f => Assert.False(string.IsNullOrWhiteSpace(f)));
    }

    [Fact]
    public void TheCatalogueIsResolvedOnce_AndTheSameListIsHandedBackAfterwards()
    {
        // Enumeration is a COM walk of every installed family. The list cannot change while the app
        // runs, so paying for it more than once would be pure cost.
        var port = new EngineFontCatalogPort(Darkraise.Win32UI.Imaging.WindowsImaging.Fonts);

        Assert.Same(port.Families, port.Families);
    }

    [Fact]
    public void AFakeCatalogue_IsConstructibleFromTheAppSuite()
    {
        // The H2-01 port canon: every type in the signature must be constructible from
        // Darkraise.Imaging.Editor.Tests, so a view-model test never needs a real DirectWrite factory.
        var fake = new FakeFontCatalog("Arial", "Segoe UI");

        Assert.IsAssignableFrom<IFontCatalogPort>(fake);

        Assert.Equal(["Arial", "Segoe UI"], fake.Families);
    }
}
