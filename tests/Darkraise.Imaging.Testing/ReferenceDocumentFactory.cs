using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Testing;

// doc 14 §Public API sketch: procedurally-built seed-deterministic documents for scripted sessions
// and benchmark rows. Every kind is a pure function of its inputs — no stored blobs, no RNG.
public enum ReferenceDocumentKind
{
    Canvas4x4Synthetic,
    Canvas24MpSingleLayer,
    Ref24Mp10Layer,
    Ref100Mp,
    Ref200Mp16BitMultiLayer,
}

public static class ReferenceDocumentFactory
{
    public static Task<Document> CreateAsync(
        ReferenceDocumentKind kind,
        EngineRuntime engine,
        CancellationToken ct = default
    ) =>
        kind switch
        {
            ReferenceDocumentKind.Canvas4x4Synthetic => Canvas4x4Synthetic(engine, ct),
            ReferenceDocumentKind.Canvas24MpSingleLayer => Canvas24MpSingleLayer(engine, ct),
            ReferenceDocumentKind.Ref24Mp10Layer => Ref24Mp10Layer(engine, ct),
            // The 100/200 MP scale rows belong to the scale.100mp/scale.200mp benchmark rows of a
            // later stage (doc 14) — this stage builds only what its own suites exercise.
            ReferenceDocumentKind.Ref100Mp => throw new NotSupportedException(
                "Ref100Mp is deferred to the scale.100mp benchmark stage."
            ),
            ReferenceDocumentKind.Ref200Mp16BitMultiLayer => throw new NotSupportedException(
                "Ref200Mp16BitMultiLayer is deferred to the scale.200mp benchmark stage."
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    // A single-background 24 MP canvas with NO post-creation structural commands, so its history log
    // starts empty (unlike Ref24Mp10Layer, whose 9 AddLayerCommand calls are themselves undoable
    // entries). This is the shape scripted sessions that need an exact forward-step entry count (e.g.
    // the ≥200-step undo guarantee, doc 11) must build on — mirrors BudgetTests.cs's own template.
    public static async Task<Document> Canvas24MpSingleLayer(
        EngineRuntime engine,
        CancellationToken ct = default
    ) =>
        await engine
            .Documents.CreateAsync(
                new SizeI(6000, 4000),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                ct
            )
            .ConfigureAwait(false);

    public static async Task<Document> Canvas4x4Synthetic(
        EngineRuntime engine,
        CancellationToken ct = default
    ) =>
        await engine
            .Documents.CreateAsync(
                new SizeI(4, 4),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                ct
            )
            .ConfigureAwait(false);

    // 24 MP background + 9 transparent raster layers stacked above it (10 layers total), well within
    // DocumentLimits — the scripted-session template for the ≥200-step undo guarantee (doc 14, doc 11).
    public static async Task<Document> Ref24Mp10Layer(
        EngineRuntime engine,
        CancellationToken ct = default
    )
    {
        var size = new SizeI(6000, 4000);
        var doc = await engine
            .Documents.CreateAsync(
                size,
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                ct
            )
            .ConfigureAwait(false);

        var anchor = doc.CurrentRevision.Root.Children[0].Id;
        for (int i = 0; i < 9; i++)
        {
            var id = NextFreeLayerId(doc);
            var layer = new RasterLayer(
                new LayerCommon(
                    id,
                    $"Layer {i + 2}",
                    true,
                    1f,
                    1f,
                    BlendMode.Normal,
                    LayerLocks.None,
                    false,
                    null,
                    LayerEffectStack.Empty,
                    0
                ),
                TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul),
                new PointI(0, 0)
            );
            var result = await doc.ExecuteAsync(
                    new AddLayerCommand(layer, new LayerInsertion(anchor, InsertRelation.Above)),
                    null,
                    ct
                )
                .ConfigureAwait(false);
            if (!result.Succeeded)
                throw new InvalidOperationException(
                    $"Ref24Mp10Layer: AddLayerCommand failed: {result.Failure?.Message}"
                );
            anchor = id;
        }
        return doc;
    }

    // No public "next free LayerId" exists on the engine surface (only the RevisionChain's internal
    // allocator has one) — compute a collision-free id by walking the live tree for the highest
    // allocated LayerId. Correct for any document built purely through public commands, since every
    // shipping command that mints an id (AddLayerCommand via caller-supplied ids, DuplicateLayers via
    // the internal allocator) only ever increases the tree's maximum.
    public static LayerId NextFreeLayerId(Document doc)
    {
        uint max = 0;
        Walk(doc.CurrentRevision.Root);
        return new LayerId(max + 1);

        void Walk(LayerNode node)
        {
            if (node.Id.Value > max)
                max = node.Id.Value;
            if (node is GroupLayer g)
                foreach (var child in g.Children)
                    Walk(child);
        }
    }
}
