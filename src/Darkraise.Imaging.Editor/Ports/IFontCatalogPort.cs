// src/Darkraise.Imaging.Editor/Ports/IFontCatalogPort.cs
namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The installed font families, for the type tool's family picker (FR-TXT-02).
///
/// <para>Deliberately NOT document-scoped, unlike every other port here. A font list belongs to the
/// machine: it is the same for every open document, it does not change while the app runs, and hanging
/// it off a document would make the picker's contents depend on which tab happened to be in front.</para>
///
/// <para>Only strings cross this seam, so the H2-01 port canon holds trivially — a view-model test
/// substitutes a list of names and never needs a DirectWrite factory.</para>
/// </summary>
public interface IFontCatalogPort
{
    /// <summary>
    /// Every installed family name, sorted, with the same instance handed back on each read: the
    /// enumeration is a COM walk of the whole system collection, and the answer cannot change under a
    /// running process.
    /// </summary>
    IReadOnlyList<string> Families { get; }
}
