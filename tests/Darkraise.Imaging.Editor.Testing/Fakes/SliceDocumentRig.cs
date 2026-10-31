using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>A real engine document behind a real <see cref="DocumentSurface"/>, for tests that must see what a slice command did to the document.</summary>
public sealed class SliceDocumentRig : IAsyncDisposable
{
    private readonly EngineRuntime _engine;

    private SliceDocumentRig(EngineRuntime engine, DocumentSurface surface)
    {
        _engine = engine;
        Surface = surface;
    }

    public DocumentSurface Surface { get; }

    public ImmutableArray<Slice> Slices => Surface.Slices;

    public int HistoryEntries => Surface.History.Snapshot.Entries.Length;

    public static async Task<SliceDocumentRig> CreateAsync(SizeI size, params Slice[] seed)
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var document = await engine.Documents.CreateAsync(
            size,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            CancellationToken.None
        );
        var rig = new SliceDocumentRig(engine, new DocumentSurface(engine.Documents, engine, document, action => action()));
        if (seed.Length > 0)
            await rig.Surface.Edit.ExecuteAsync(new SetSlicesCommand([.. seed]));
        return rig;
    }

    public async ValueTask DisposeAsync()
    {
        await Surface.CloseAsync();
        await _engine.DisposeAsync();
    }
}
