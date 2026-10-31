using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The engine's document-creation seam for pixels the app already holds, narrowed to app-constructible
/// types the way <see cref="IDocumentOpenPort"/> narrows the open funnel.
/// </summary>
public interface IDocumentCreatePort
{
    /// <summary>
    /// Adopts the surface behind <paramref name="read"/> as a new document's background layer.
    /// <para>
    /// Ownership: the implementation adopts the surface but never releases it. The caller owns
    /// <paramref name="read"/> and must dispose it exactly once <em>after</em> this returns — disposing
    /// first frees the tiles the engine is about to AddRef, and never disposing leaks them. Neither
    /// mistake is visible in the happy path.
    /// </para>
    /// </summary>
    /// <param name="workingDefault">
    /// The working profile untagged pixels are assumed to be in. No working-profile preference exists
    /// yet, so this parameter is where one plugs in.
    /// </param>
    /// <param name="read">The clipboard read whose surface becomes the new document's background layer.</param>
    /// <param name="ppi">The new document's pixels per inch.</param>
    /// <param name="depth">The new document's colour depth.</param>
    /// <param name="policy">What to do with a source profile that differs from the working one.</param>
    /// <param name="ct">Cancels the creation.</param>
    /// <param name="slices">The new document's slices from the start, with no history entry; null for none.</param>
    Task<OpenedDocument> CreateFromSurfaceAsync(
        ClipboardReadResult read,
        double ppi,
        ColorDepth depth,
        ColorProfileId workingDefault,
        ImportColorPolicy policy,
        CancellationToken ct,
        ImmutableArray<Slice>? slices = null
    );
}
