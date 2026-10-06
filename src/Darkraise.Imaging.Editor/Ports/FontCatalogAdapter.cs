// src/Darkraise.Imaging.Editor/Ports/FontCatalogAdapter.cs
using System.Collections.Immutable;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// <see cref="IFontCatalogPort"/> over the engine's <see cref="FontCatalog"/> — which had no production
/// caller before the type tool, only engine tests.
///
/// <para>The engine is the right side of the boundary for this even though enumeration looks like a
/// system-services concern. DirectWrite's factory and system font collection are process-wide
/// singletons, so the names this hands the picker are the same ones
/// <c>TextLayoutBuilder</c> will resolve against when it lays the text out. An app-side enumeration
/// through a factory of its own would be a second opinion with nothing keeping the two in agreement.</para>
/// </summary>
public sealed class EngineFontCatalogPort : IFontCatalogPort
{
    // IReadOnlyList rather than ImmutableArray as the cached type on purpose: ImmutableArray is a
    // struct, so caching one and exposing it through the interface would box a fresh wrapper on every
    // read of a list that never changes.
    private readonly Lazy<IReadOnlyList<string>> _families = new(
        Enumerate,
        LazyThreadSafetyMode.ExecutionAndPublication
    );

    public IReadOnlyList<string> Families => _families.Value;

    private static IReadOnlyList<string> Enumerate()
    {
        // The catalog is created and released around the one enumeration rather than held: everything
        // this port promises is computed here, once, and a COM wrapper kept alive for the process to
        // serve a cached array would be dead weight.
        using var catalog = new FontCatalog();

        // Blocking on the engine's async shape is safe and is what the port's synchronous contract
        // needs: GetFamiliesAsync is a Task.Run over straight-line COM calls, so there is no captured
        // context to deadlock against, and this runs at most once per process.
        var families = catalog.GetFamiliesAsync(CancellationToken.None).GetAwaiter().GetResult();

        return
        [
            .. families
                .Select(f => f.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }
}
