// src/Darkraise.Imaging.Editor/Ports/FontCatalogAdapter.cs
using System.Collections.Immutable;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// <see cref="IFontCatalogPort"/> over the engine's <see cref="IFontCatalog"/> (the runtime's
/// <c>Fonts</c>), so the picker lists the same names the text backend resolves when it lays the text out.
/// An enumeration of the app's own would be a second opinion with nothing keeping the two in agreement.
/// </summary>
public sealed class EngineFontCatalogPort(IFontCatalog? catalog) : IFontCatalogPort
{
    // IReadOnlyList rather than ImmutableArray as the cached type on purpose: ImmutableArray is a
    // struct, so caching one and exposing it through the interface would box a fresh wrapper on every
    // read of a list that never changes.
    private readonly Lazy<IReadOnlyList<string>> _families = new(
        () => Enumerate(catalog),
        LazyThreadSafetyMode.ExecutionAndPublication
    );

    public IReadOnlyList<string> Families => _families.Value;

    private static IReadOnlyList<string> Enumerate(IFontCatalog? catalog)
    {
        if (catalog is null)
            return [];

        // Blocking on the engine's async shape is safe and is what the port's synchronous contract
        // needs: GetFamiliesAsync is a Task.Run over straight-line COM calls, so there is no captured
        // context to deadlock against, and this runs at most once per process.
        var families = catalog.GetFamiliesAsync(CancellationToken.None).GetAwaiter().GetResult();

        return
        [
            .. families.Select(f => f.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Order(StringComparer.OrdinalIgnoreCase),
        ];
    }
}
