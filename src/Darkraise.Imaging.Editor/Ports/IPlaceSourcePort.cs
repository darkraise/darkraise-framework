using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The two engine calls Place needs (FR-FILE-13): decode a file into a source surface, then adopt that
/// surface into an open document as a placed layer. Every type named here is constructible from
/// Darkfoto.App.Tests, per the H2-01 port canon.
/// </summary>
/// <remarks>
/// The adopt takes a bare <see cref="TileSurface"/> rather than the <see cref="PlacedSourceResult"/> that
/// produced it, so an implementation cannot dispose the load result: the result's single release belongs
/// to whoever called <see cref="LoadAsync"/> and must happen after the adopt, never inside it.
/// </remarks>
public interface IPlaceSourcePort
{
    Task<PlacedSourceResult> LoadAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    );

    Task<CommandResult> PlaceAsync(
        IDocumentSurface target,
        TileSurface source,
        string layerName,
        CancellationToken ct
    );
}
