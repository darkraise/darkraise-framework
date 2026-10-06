using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// Store-less uniform surfaces have no buffer references, so PlacedSourceResult.Dispose is a safe no-op
/// against this fake. Nothing here can observe the release; that is what the real-engine tests are for.
/// </summary>
public sealed class FakePlaceSourcePort : IPlaceSourcePort
{
    public int LoadCount { get; private set; }
    public int PlaceCount { get; private set; }
    public string? LastPath { get; private set; }

    /// <summary>Every path handed to <see cref="LoadAsync"/>, in call order — a caller that forwards a
    /// batch is only pinned by identity, never by a count that a repeated path also satisfies.</summary>
    public List<string> LoadedPaths { get; } = [];

    public IProgress<OperationProgress>? LastProgress { get; private set; }
    public IDocumentSurface? LastTarget { get; private set; }
    public TileSurface? LastSource { get; private set; }
    public string? LastLayerName { get; private set; }
    public SizeI SourceSize { get; set; } = new(8, 8);
    public ImmutableArray<ImportWarning> Warnings { get; set; } = [];
    public Exception? LoadThrows { get; set; }
    public Exception? PlaceThrows { get; set; }
    public CommandResult Result { get; set; } = CommandResult.Ok();

    /// <summary>Holds the decode open so a test can act while Place is suspended inside it.</summary>
    public Task? LoadGate { get; set; }

    /// <summary>
    /// Full control over timing, progress reporting and cancellation observation per call — the plain
    /// gate/throw fields above cannot simulate an in-flight decode that reports progress. Takes priority
    /// over <see cref="LoadGate"/> and <see cref="LoadThrows"/> when set, matching FakeDocumentOpenPort's
    /// AsyncSurfaceFactory shape.
    /// </summary>
    public Func<
        string,
        IProgress<OperationProgress>?,
        CancellationToken,
        Task<PlacedSourceResult>
    >? AsyncLoadFactory { get; set; }

    public async Task<PlacedSourceResult> LoadAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        LoadCount++;
        LastPath = path;
        LoadedPaths.Add(path);
        LastProgress = progress;
        if (AsyncLoadFactory is { } factory)
            return await factory(path, progress, ct).ConfigureAwait(false);
        if (LoadGate is { } gate)
            await gate.ConfigureAwait(false);
        if (LoadThrows is { } ex)
            throw ex;
        return new PlacedSourceResult(
            TileSurface.CreateUniform(SourceSize, TileFormat.Bgra8, 0ul),
            Warnings
        );
    }

    public Task<CommandResult> PlaceAsync(
        IDocumentSurface target,
        TileSurface source,
        string layerName,
        CancellationToken ct
    )
    {
        PlaceCount++;
        LastTarget = target;
        LastSource = source;
        LastLayerName = layerName;
        if (PlaceThrows is { } ex)
            return Task.FromException<CommandResult>(ex);
        return Task.FromResult(Result);
    }
}
