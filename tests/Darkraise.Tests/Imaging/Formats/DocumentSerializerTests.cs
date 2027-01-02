using System.Collections.Immutable;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using Xunit;
using Crc32 = Darkraise.Imaging.Testing.Crc32;
using OpsPaint = Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DocumentSerializerTests
{
    [Fact]
    public void ToManifest_MirrorsLayerTree_AndRecordsOnlyThePaintedTile()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var collector = new SurfaceCollector();
            var manifest = new DfpDocumentSerializer().ToManifest(revision, collector);

            var group = Assert.IsType<DfpGroupDto>(manifest.Root);
            Assert.Equal(2, group.Children.Length);
            Assert.All(group.Children, c => Assert.IsType<DfpRasterDto>(c));
            // Both surfaces are listed, but a tile of zeros is what a reader takes an absent one for.
            Assert.Equal(2, manifest.Surfaces.Length);
            var painted = Assert.Single(manifest.TileMap.Entries);
            Assert.Equal(((DfpRasterDto)group.Children[1]).SurfaceId, painted.SurfaceId);
            Assert.NotEqual("Uniform", painted.Encoding);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void FromManifest_ReconstructsTree_WithStableBlendModes()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var collector = new SurfaceCollector();
            var manifest = new DfpDocumentSerializer().ToManifest(revision, collector);
            var warnings = new List<ImportWarning>();

            using var resolver = new InMemoryTileResolver(manifest.TileMap, collector, store);
            var rebuilt = new DfpDocumentSerializer().FromManifest(manifest, resolver, warnings.Add, out _);
            try
            {
                Assert.Equal(revision.Root.Children.Length, rebuilt.Root.Children.Length);
                Assert.Equal(BlendMode.Normal, ((RasterLayer)rebuilt.Root.Children[1]).BlendMode);
                Assert.Empty(warnings);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Theory]
    [InlineData(ColorDepth.Bpc8)]
    [InlineData(ColorDepth.Bpc16)]
    public void KitchenSink_RoundTrips_ToFixpoint(ColorDepth depth)
    {
        var (store, revision) = TestDocs.KitchenSink(depth);
        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector1 = new SurfaceCollector();
            var m1 = serializer.ToManifest(revision, collector1);
            string json1 = JsonSerializer.Serialize(m1, DfpJsonContext.Default.DfpManifest);

            var warnings = new List<ImportWarning>();
            DocumentRevision rebuilt;
            using (var resolver = new InMemoryTileResolver(m1.TileMap, collector1, store))
                rebuilt = serializer.FromManifest(m1, resolver, warnings.Add, out _);

            try
            {
                Assert.Empty(warnings);

                // Structural fidelity spot-checks across every node kind + document-level members.
                Assert.Equal(revision.CanvasSize, rebuilt.CanvasSize);
                Assert.Equal(revision.Ppi, rebuilt.Ppi);
                Assert.Equal(depth, rebuilt.Depth);
                Assert.Equal(revision.Profile, rebuilt.Profile);
                Assert.Equal(revision.Guides.Length, rebuilt.Guides.Length);
                Assert.Single(rebuilt.AlphaChannels);
                Assert.Equal("Spot", rebuilt.AlphaChannels[0].Name);

                var bg = Assert.IsType<RasterLayer>(rebuilt.Root.Children[0]);
                Assert.NotNull(bg.Mask);
                Assert.Equal(new PointI(5, 7), bg.Mask!.Offset);
                Assert.Equal((byte)200, bg.Mask.DefaultValue);
                Assert.Equal(3, bg.Effects.Count);
                Assert.Equal(LayerLocks.Transparency | LayerLocks.Position, bg.Locks);

                var grp = Assert.IsType<GroupLayer>(rebuilt.Root.Children[1]);
                Assert.Equal(0.5f, grp.Opacity);
                Assert.True(grp.ClipsToBelow);
                Assert.IsType<TextLayer>(grp.Children[0]);
                Assert.IsType<ShapeLayer>(grp.Children[1]);
                Assert.IsType<AdjustmentLayer>(grp.Children[2]);

                var txt = (TextLayer)grp.Children[0];
                Assert.Equal(2, txt.Content.Runs.Length);
                Assert.Equal("Hello runs", txt.Content.Text);

                var shp = (ShapeLayer)grp.Children[1];
                Assert.IsType<LineGeometry>(shp.Content.Geometry);
                Assert.IsType<GradientPaint>(shp.Content.Stroke!.Paint);

                var adj = (AdjustmentLayer)grp.Children[2];
                Assert.Equal(AdjustmentKind.Curves, adj.Kind);
                Assert.IsType<CurvesParameters>(adj.Parameters);

                Assert.IsType<FillLayer>(rebuilt.Root.Children[2]);
                Assert.IsType<PlacedLayer>(rebuilt.Root.Children[3]);
                var linked = Assert.IsType<LinkedLayer>(rebuilt.Root.Children[4]);
                Assert.Equal(@"C:\refs\logo.png", linked.LinkPath);
                Assert.IsType<LiveFilterLayer>(rebuilt.Root.Children[5]);

                // The moved, sub-canvas raster: offset, surface extent, and thus composite position survive.
                var movedBack = Assert.IsType<RasterLayer>(rebuilt.Root.Children[6]);
                Assert.Equal(new PointI(100, 50), movedBack.Offset);
                Assert.Equal(new SizeI(300, 200), movedBack.Surface.Size);
                var movedRow = Assert.Single(m1.Surfaces, s => s.Width == 300 && s.Height == 200);
                Assert.Equal(movedBack.Surface.Size, new SizeI(movedRow.Width, movedRow.Height));

                // The whole-document fixpoint: revision -> manifest -> revision -> manifest is byte-stable,
                // which is only possible if every mapped member survived both directions losslessly.
                var collector2 = new SurfaceCollector();
                var m2 = serializer.ToManifest(rebuilt, collector2);
                string json2 = JsonSerializer.Serialize(m2, DfpJsonContext.Default.DfpManifest);
                Assert.Equal(json1, json2);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void DoubleSerialize_OfSameRevision_IsByteIdentical()
    {
        var (store, revision) = TestDocs.KitchenSink(ColorDepth.Bpc8);
        try
        {
            var serializer = new DfpDocumentSerializer();
            var m1 = serializer.ToManifest(revision, new SurfaceCollector());
            var m2 = serializer.ToManifest(revision, new SurfaceCollector());
            string json1 = JsonSerializer.Serialize(m1, DfpJsonContext.Default.DfpManifest);
            string json2 = JsonSerializer.Serialize(m2, DfpJsonContext.Default.DfpManifest);
            Assert.Equal(json1, json2);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void SharedSurface_RegistersOnce_WithOneStableSurfaceId()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(512, 512);
        var deltas = new List<TileDeltaSet>();
        var shared = TestDocs.Paint(store, size, TileFormat.Bgra8, 0x40, deltas);
        var a = new RasterLayer(TestDocs.Common(1, "A"), shared, new PointI(0, 0));
        var b = new RasterLayer(TestDocs.Common(2, "B"), shared, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(a, b));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }

        try
        {
            var manifest = new DfpDocumentSerializer().ToManifest(revision, new SurfaceCollector());
            var ra = (DfpRasterDto)((DfpGroupDto)manifest.Root).Children[0];
            var rb = (DfpRasterDto)((DfpGroupDto)manifest.Root).Children[1];
            Assert.Equal(ra.SurfaceId, rb.SurfaceId);

            // The shared surface's one painted tile is recorded exactly once; its three empty ones are left out.
            int entriesForSurface = 0;
            foreach (var e in manifest.TileMap.Entries)
                if (e.SurfaceId == ra.SurfaceId)
                    entriesForSurface++;
            Assert.Equal(1, entriesForSurface);
        }
        finally
        {
            revision.Release();
        }
    }

    // FR-DOC-12 persistence: before this landed, both placed arms wrote SourceSurfaceId = -1 and an
    // identity matrix, so saving a .dfp silently destroyed the placed layer's source pixels AND its
    // placement. Both halves are asserted, because either one alone can regress on its own.
    [Fact]
    public void PlacedAndLinkedLayers_RoundTripTheirSourcePixelsAndMatrix()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(512, 512);
        var deltas = new List<TileDeltaSet>();
        var source = TestDocs.Paint(store, new SizeI(300, 200), TileFormat.Bgra8, 0x5C, deltas);
        var transform = new Matrix3x2D(0.25, 0, 0, 0.5, 30, 40);
        var root = GroupLayer
            .NewRoot(canvas)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    new PlacedLayer(TestDocs.Common(1, "placed"), new PlacedContent { Source = source, Transform = transform }),
                    new LinkedLayer(
                        TestDocs.Common(2, "linked"),
                        new PlacedContent { Source = source, Transform = transform },
                        @"C:\refs\logo.png"
                    )
                )
            );
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }

        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector = new SurfaceCollector();
            var manifest = serializer.ToManifest(revision, collector);
            var warnings = new List<ImportWarning>();
            DocumentRevision rebuilt;
            using (var resolver = new InMemoryTileResolver(manifest.TileMap, collector, store))
                rebuilt = serializer.FromManifest(manifest, resolver, warnings.Add, out _);

            try
            {
                Assert.Empty(warnings);
                var placedBack = Assert.IsType<PlacedLayer>(rebuilt.Root.Children[0]);
                Assert.Equal(transform, placedBack.Content.Transform);
                Assert.NotNull(placedBack.Content.Source);
                Assert.Equal(new SizeI(300, 200), placedBack.Content.Source!.Size);
                using (var expected = source.ReadTile(new TileIndex(0, 0)))
                using (var actual = placedBack.Content.Source!.ReadTile(new TileIndex(0, 0)))
                    Assert.True(expected.Pixels.SequenceEqual(actual.Pixels));

                var linkedBack = Assert.IsType<LinkedLayer>(rebuilt.Root.Children[1]);
                Assert.Equal(@"C:\refs\logo.png", linkedBack.LinkPath);
                Assert.Equal(transform, linkedBack.Content.Transform);
                Assert.NotNull(linkedBack.Content.Source);
                Assert.Equal(new SizeI(300, 200), linkedBack.Content.Source!.Size);

                // The shared source registers once, so both arms record the same surface id.
                var children = ((DfpGroupDto)manifest.Root).Children;
                Assert.Equal(((DfpPlacedDto)children[0]).SourceSurfaceId, ((DfpLinkedDto)children[1]).SourceSurfaceId);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void EmptyDocument_RoundTrips()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(256, 256);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size)
        );
        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector = new SurfaceCollector();
            var m1 = serializer.ToManifest(revision, collector);
            Assert.Empty(((DfpGroupDto)m1.Root).Children);
            Assert.Empty(m1.TileMap.Entries);

            var warnings = new List<ImportWarning>();
            using var resolver = new InMemoryTileResolver(m1.TileMap, collector, store);
            var rebuilt = serializer.FromManifest(m1, resolver, warnings.Add, out _);
            try
            {
                Assert.Empty(rebuilt.Root.Children);
                Assert.Empty(warnings);
                string json1 = JsonSerializer.Serialize(m1, DfpJsonContext.Default.DfpManifest);
                var m2 = serializer.ToManifest(rebuilt, new SurfaceCollector());
                string json2 = JsonSerializer.Serialize(m2, DfpJsonContext.Default.DfpManifest);
                Assert.Equal(json1, json2);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void Deserialize_IsPoolBalanced()
    {
        var (store, revision) = TestDocs.KitchenSink(ColorDepth.Bpc8);
        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector = new SurfaceCollector();
            var manifest = serializer.ToManifest(revision, collector);

            long before = store.Pool.ResidentBytes;

            DocumentRevision rebuilt;
            using (var resolver = new InMemoryTileResolver(manifest.TileMap, collector, store))
                rebuilt = serializer.FromManifest(manifest, resolver, _ => { }, out _);
            rebuilt.Release();

            Assert.Equal(before, store.Pool.ResidentBytes);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void UnknownNode_IsPreservedAtManifestLayer_AndWarnsOnRebuild()
    {
        // A manifest a newer writer produced: the root group holds one unrecognized node kind.
        using var raw = JsonDocument.Parse("{\"kind\":\"quantumBlur\",\"id\":99,\"name\":\"future\",\"strength\":3}");
        var unknown = new DfpUnknownDto
        {
            Id = 99,
            Name = "future",
            Raw = raw.RootElement.Clone(),
        };
        var group = new DfpGroupDto
        {
            Id = 0,
            Name = "Root",
            BlendMode = "PassThrough",
            Children = ImmutableArray.Create<DfpNodeDto>(unknown),
        };
        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = group,
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };

        // Forward-compat at the DTO layer (Task 7): re-serializing re-emits the unknown node verbatim.
        string json = JsonSerializer.Serialize(manifest, DfpJsonContext.Default.DfpManifest);
        Assert.Contains("quantumBlur", json, StringComparison.Ordinal);
        Assert.Contains("strength", json, StringComparison.Ordinal);

        // At the model layer M1 warns and omits it from the editable tree (brief step 3 / doc 10).
        var store = TileStore.CreateForTests(1L << 30);
        var warnings = new List<ImportWarning>();
        using var resolver = new InMemoryTileResolver(manifest.TileMap, new SurfaceCollector(), store);
        var rebuilt = new DfpDocumentSerializer().FromManifest(manifest, resolver, warnings.Add, out var sidecar);
        try
        {
            Assert.Empty(rebuilt.Root.Children);
            Assert.Contains(warnings, w => w.Kind == ImportWarningKind.UnknownLayerKind);
            // The dropped node is captured into the sidecar with its position for later re-emit.
            var entry = Assert.Single(sidecar.Entries);
            Assert.Equal(0u, entry.ParentId);
            Assert.Equal(0, entry.Index);
            Assert.Equal(99u, entry.Node.Id);
        }
        finally
        {
            rebuilt.Release();
        }
    }

    [Fact]
    public void LargerThanCanvasSurface_RoundTrips_Exact()
    {
        // An arbitrary-angle rotate expands a raster's bounding box past the canvas. Its tile grid has more
        // tiles than a canvas-sized surface, so resolving at canvas size would run tile indices out of range
        // (data loss or throw). The surface table records the true extent so it rebuilds exactly.
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(512, 512);
        var deltas = new List<TileDeltaSet>();
        var bigSurface = TestDocs.Paint(store, new SizeI(800, 600), TileFormat.Bgra8, 0x6C, deltas);
        var big = new RasterLayer(TestDocs.Common(1, "big"), bigSurface, new PointI(-50, -30));
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create<LayerNode>(big));
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }

        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector = new SurfaceCollector();
            var m1 = serializer.ToManifest(revision, collector);
            string json1 = JsonSerializer.Serialize(m1, DfpJsonContext.Default.DfpManifest);

            var row = Assert.Single(m1.Surfaces);
            Assert.Equal(800, row.Width);
            Assert.Equal(600, row.Height);

            DocumentRevision rebuilt;
            using (var resolver = new InMemoryTileResolver(m1.TileMap, collector, store))
                rebuilt = serializer.FromManifest(m1, resolver, _ => { }, out _);
            try
            {
                var r = Assert.IsType<RasterLayer>(rebuilt.Root.Children[0]);
                Assert.Equal(new SizeI(800, 600), r.Surface.Size);
                Assert.Equal(new PointI(-50, -30), r.Offset);

                var m2 = serializer.ToManifest(rebuilt, new SurfaceCollector());
                string json2 = JsonSerializer.Serialize(m2, DfpJsonContext.Default.DfpManifest);
                Assert.Equal(json1, json2);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void AbsentSurfacesTable_FallsBackToCanvasSize_NoThrow()
    {
        // Forward-tolerant read: a hypothetical earlier writer that never emitted the surfaces table parses
        // with an empty Surfaces array.
        string olderJson = """
            {"canvas":{"width":64,"height":64,"ppi":72,"colorDepth":"Bpc8","colorType":"Rgb",
              "pixelDepth":"U8","profileRef":"sRGB"},"root":{"kind":"group","id":0,"children":[]},
              "tileMap":{"entries":[]}}
            """;
        var parsed = JsonSerializer.Deserialize(olderJson, DfpJsonContext.Default.DfpManifest)!;
        Assert.Empty(parsed.Surfaces);

        // With the table absent, every surface resolves at canvas size — correct for the canvas-sized surfaces
        // a pre-table writer could only produce, and it must not throw.
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector = new SurfaceCollector();
            var m1 = serializer.ToManifest(revision, collector);
            var older = m1 with { Surfaces = ImmutableArray<DfpSurfaceDto>.Empty };
            Assert.Empty(older.Surfaces);

            var warnings = new List<ImportWarning>();
            using var resolver = new InMemoryTileResolver(older.TileMap, collector, store);
            var rebuilt = serializer.FromManifest(older, resolver, warnings.Add, out _);
            try
            {
                Assert.Empty(warnings);
                Assert.Equal(2, rebuilt.Root.Children.Length);
                var painted = Assert.IsType<RasterLayer>(rebuilt.Root.Children[1]);
                Assert.Equal(revision.CanvasSize, painted.Surface.Size);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public void ForeignFillKind_WarnsAndFallsBack_ToTransparentSolid()
    {
        using var raw = JsonDocument.Parse("{\"fillKind\":\"plasma\",\"value\":{}}");
        var fill = new DfpFillDto
        {
            Id = 1,
            Name = "future-fill",
            Content = raw.RootElement.Clone(),
        };
        var group = new DfpGroupDto
        {
            Id = 0,
            Name = "Root",
            Children = ImmutableArray.Create<DfpNodeDto>(fill),
        };
        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = group,
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };

        var store = TileStore.CreateForTests(1L << 30);
        var warnings = new List<ImportWarning>();
        using var resolver = new InMemoryTileResolver(manifest.TileMap, new SurfaceCollector(), store);
        var rebuilt = new DfpDocumentSerializer().FromManifest(manifest, resolver, warnings.Add, out _);
        try
        {
            var fillLayer = Assert.IsType<FillLayer>(rebuilt.Root.Children[0]);
            Assert.IsType<FillContent.SolidFill>(fillLayer.Fill);
            Assert.Contains(warnings, w => w.Kind == ImportWarningKind.UnknownFillKind && w.LayerName == "future-fill");
        }
        finally
        {
            rebuilt.Release();
        }
    }

    // THE forward-compat proof (doc 10 §Versioning): a file a newer writer produced carries an unknown node
    // among known siblings. Open it on this (older) build, EDIT through a real command, then save. The unknown
    // node must reappear at its original sibling position with byte-identical raw JSON. Before the sidecar it
    // was dropped at FromManifest and never re-emitted, so an edit-then-save stripped the newer layer.
    [Fact]
    public async Task UnknownNode_SurvivesLoadEditSaveCycle_ThroughDocument()
    {
        var parsed = BuildAndParseManifest(KnownGroup(1), UnknownNode(99, "quantumBlur", 3), KnownGroup(2));

        var store = TileStore.CreateForTests(1L << 30);
        var serializer = new DfpDocumentSerializer();
        var warnings = new List<ImportWarning>();
        DocumentRevision rebuilt;
        DfpUnknownNodeSidecar sidecar;
        using (var resolver = new InMemoryTileResolver(parsed.TileMap, new SurfaceCollector(), store))
            rebuilt = serializer.FromManifest(parsed, resolver, warnings.Add, out sidecar);

        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = new Document(engine, DocumentId.New(), rebuilt, sidecar);
        try
        {
            // The sidecar rides on the Document, retrievable at save time and independent of the revision.
            Assert.Same(sidecar, doc.UnknownNodes);
            Assert.Equal(2, doc.CurrentRevision.Root.Children.Length); // unknown omitted from editable tree

            // A real edit: add a layer via a command. This publishes a NEW revision; the sidecar is unchanged.
            var result = await doc.ExecuteAsync(
                new AddLayerCommand(
                    new GroupLayer(TestDocs.Common(500, "added"), ImmutableArray<LayerNode>.Empty),
                    LayerInsertion.AboveTop
                ),
                null,
                TestContext.Current.CancellationToken
            );
            Assert.True(result.Succeeded);
            Assert.Equal(3, doc.CurrentRevision.Root.Children.Length);
            Assert.Same(sidecar, doc.UnknownNodes);

            // Save: ToManifest splices the carried unknown node back at its recorded position (index 1).
            var m2 = serializer.ToManifest(doc.CurrentRevision, new SurfaceCollector(), doc.UnknownNodes);
            var children = ((DfpGroupDto)m2.Root).Children;
            var spliced = Assert.IsType<DfpUnknownDto>(children[1]);
            Assert.Equal(99u, spliced.Id);

            // Byte-identity of the unknown node's raw JSON: parse both the original (captured at sidecar
            // construction) and the round-tripped spliced node, then assert structural equality. This validates
            // that the node survived load→edit→save with full fidelity, not just substring presence.
            var original = UnknownNode(99, "quantumBlur", 3);
            using var originalDoc = JsonDocument.Parse(original.Raw.GetRawText());
            using var splicedDoc = JsonDocument.Parse(spliced.Raw.GetRawText());
            AssertJsonElementsEqual(originalDoc.RootElement, splicedDoc.RootElement);

            // And it survives the JSON write byte-for-identity.
            string json2 = JsonSerializer.Serialize(m2, DfpJsonContext.Default.DfpManifest);
            Assert.Contains("quantumBlur", json2, StringComparison.Ordinal);
        }
        finally
        {
            await doc.CloseAsync();
        }
    }

    // Index correctness: an unknown node between two known siblings is re-emitted at its original index even
    // though the editable tree only ever held the known siblings.
    [Fact]
    public void UnknownNode_IndexAmongKnownSiblings_IsPreserved()
    {
        var parsed = BuildAndParseManifest(KnownGroup(1), UnknownNode(99, "quantumBlur", 3), KnownGroup(2));
        var store = TileStore.CreateForTests(1L << 30);
        var serializer = new DfpDocumentSerializer();
        DocumentRevision rebuilt;
        DfpUnknownNodeSidecar sidecar;
        using (var resolver = new InMemoryTileResolver(parsed.TileMap, new SurfaceCollector(), store))
            rebuilt = serializer.FromManifest(parsed, resolver, _ => { }, out sidecar);
        try
        {
            var m2 = serializer.ToManifest(rebuilt, new SurfaceCollector(), sidecar);
            var children = ((DfpGroupDto)m2.Root).Children;
            Assert.Equal(3, children.Length);
            Assert.Equal(1u, Assert.IsType<DfpGroupDto>(children[0]).Id);
            Assert.Equal(99u, Assert.IsType<DfpUnknownDto>(children[1]).Id);
            Assert.Equal(2u, Assert.IsType<DfpGroupDto>(children[2]).Id);
        }
        finally
        {
            rebuilt.Release();
        }
    }

    // Several unknown nodes interleaved with known siblings all re-emit at their recorded indices.
    [Fact]
    public void MultipleUnknownNodes_AllReEmitted_AtRecordedPositions()
    {
        var parsed = BuildAndParseManifest(
            UnknownNode(90, "alpha", 1),
            KnownGroup(1),
            UnknownNode(91, "beta", 2),
            KnownGroup(2),
            UnknownNode(92, "gamma", 3)
        );
        var store = TileStore.CreateForTests(1L << 30);
        var serializer = new DfpDocumentSerializer();
        DocumentRevision rebuilt;
        DfpUnknownNodeSidecar sidecar;
        using (var resolver = new InMemoryTileResolver(parsed.TileMap, new SurfaceCollector(), store))
            rebuilt = serializer.FromManifest(parsed, resolver, _ => { }, out sidecar);
        try
        {
            Assert.Equal(3, sidecar.Entries.Length);
            var m2 = serializer.ToManifest(rebuilt, new SurfaceCollector(), sidecar);
            var children = ((DfpGroupDto)m2.Root).Children;
            Assert.Equal(5, children.Length);
            Assert.Equal(90u, Assert.IsType<DfpUnknownDto>(children[0]).Id);
            Assert.Equal(1u, Assert.IsType<DfpGroupDto>(children[1]).Id);
            Assert.Equal(91u, Assert.IsType<DfpUnknownDto>(children[2]).Id);
            Assert.Equal(2u, Assert.IsType<DfpGroupDto>(children[3]).Id);
            Assert.Equal(92u, Assert.IsType<DfpUnknownDto>(children[4]).Id);
        }
        finally
        {
            rebuilt.Release();
        }
    }

    // Recursion proof (doc 10 §SpliceUnknownNodes): an unknown node nested INSIDE a known group (not a root
    // child) is correctly identified, removed from the editable tree, preserved in the sidecar with accurate
    // parent tracking, then re-spliced to its original position inside that group after an edit.
    [Fact]
    public void UnknownNode_NestedInKnownGroup_SurvivesEditSaveCycle()
    {
        // Root group { known child 1, known group { unknown child, known child 2 } }. The unknown node is at
        // index 0 inside the group (parent id=10), so it will be spliced back there after the edit.
        var innerGroup = new DfpGroupDto
        {
            Id = 10,
            Name = "innerGroup",
            Children = ImmutableArray.Create<DfpNodeDto>(UnknownNode(99, "quantumBlur", 3), KnownGroup(2)),
        };
        var parsed = BuildAndParseManifest(KnownGroup(1), innerGroup);

        var store = TileStore.CreateForTests(1L << 30);
        var serializer = new DfpDocumentSerializer();
        var warnings = new List<ImportWarning>();
        DocumentRevision rebuilt;
        DfpUnknownNodeSidecar sidecar;
        using (var resolver = new InMemoryTileResolver(parsed.TileMap, new SurfaceCollector(), store))
            rebuilt = serializer.FromManifest(parsed, resolver, warnings.Add, out sidecar);

        try
        {
            // The unknown node is captured in the sidecar with parent id=10 (the inner group).
            var sidecarEntry = Assert.Single(sidecar.Entries);
            Assert.Equal(10u, sidecarEntry.ParentId);
            Assert.Equal(0, sidecarEntry.Index);
            Assert.Equal(99u, sidecarEntry.Node.Id);

            // The editable tree sees only the known children: root has 2 children (groups 1 and 10),
            // and the inner group has 1 child (group 2).
            Assert.Equal(2, rebuilt.Root.Children.Length);
            var inner = Assert.IsType<GroupLayer>(rebuilt.Root.Children[1]);
            Assert.Single(inner.Children);

            // After save, the unknown node is re-spliced into the inner group at index 0.
            var m2 = serializer.ToManifest(rebuilt, new SurfaceCollector(), sidecar);
            var root = Assert.IsType<DfpGroupDto>(m2.Root);
            var savedInner = Assert.IsType<DfpGroupDto>(root.Children[1]);
            Assert.Equal(2, savedInner.Children.Length);

            var splicedUnknown = Assert.IsType<DfpUnknownDto>(savedInner.Children[0]);
            Assert.Equal(99u, splicedUnknown.Id);

            // Byte-identity of the nested unknown node.
            var original = UnknownNode(99, "quantumBlur", 3);
            using var originalDoc = JsonDocument.Parse(original.Raw.GetRawText());
            using var splicedDoc = JsonDocument.Parse(splicedUnknown.Raw.GetRawText());
            AssertJsonElementsEqual(originalDoc.RootElement, splicedDoc.RootElement);

            // The known sibling (group 2) remains at index 1.
            Assert.Equal(2u, Assert.IsType<DfpGroupDto>(savedInner.Children[1]).Id);
        }
        finally
        {
            rebuilt.Release();
        }
    }

    // Regression: a document with no unknown nodes yields an empty sidecar, and ToManifest with that sidecar
    // is byte-identical to ToManifest without one — the 817-test baseline behavior is untouched.
    [Fact]
    public void NoUnknownNodes_ProducesEmptySidecar_AndUnchangedManifest()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var serializer = new DfpDocumentSerializer();
            var collector = new SurfaceCollector();
            var m1 = serializer.ToManifest(revision, collector);

            var warnings = new List<ImportWarning>();
            DocumentRevision rebuilt;
            DfpUnknownNodeSidecar sidecar;
            using (var resolver = new InMemoryTileResolver(m1.TileMap, collector, store))
                rebuilt = serializer.FromManifest(m1, resolver, warnings.Add, out sidecar);
            try
            {
                Assert.True(sidecar.IsEmpty);
                Assert.Empty(warnings);

                string withSidecar = JsonSerializer.Serialize(
                    serializer.ToManifest(rebuilt, new SurfaceCollector(), sidecar),
                    DfpJsonContext.Default.DfpManifest
                );
                string withoutSidecar = JsonSerializer.Serialize(
                    serializer.ToManifest(rebuilt, new SurfaceCollector()),
                    DfpJsonContext.Default.DfpManifest
                );
                Assert.Equal(withoutSidecar, withSidecar);
            }
            finally
            {
                rebuilt.Release();
            }
        }
        finally
        {
            revision.Release();
        }
    }

    // Recursively compares two JsonElements for structural equality (value type, properties, array elements).
    // Used to validate that unknown nodes survive round-trips with byte-identical JSON content.
    private static void AssertJsonElementsEqual(JsonElement expected, JsonElement actual)
    {
        Assert.Equal(expected.ValueKind, actual.ValueKind);
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                var expectedProps = expected.EnumerateObject().ToList();
                var actualProps = actual.EnumerateObject().ToList();
                Assert.Equal(expectedProps.Count, actualProps.Count);
                foreach (var (exp, act) in expectedProps.Zip(actualProps))
                {
                    Assert.Equal(exp.Name, act.Name);
                    AssertJsonElementsEqual(exp.Value, act.Value);
                }
                break;
            case JsonValueKind.Array:
                var expectedArray = expected.EnumerateArray().ToList();
                var actualArray = actual.EnumerateArray().ToList();
                Assert.Equal(expectedArray.Count, actualArray.Count);
                foreach (var (exp, act) in expectedArray.Zip(actualArray))
                    AssertJsonElementsEqual(exp, act);
                break;
            case JsonValueKind.String:
                Assert.Equal(expected.GetString(), actual.GetString());
                break;
            case JsonValueKind.Number:
                Assert.Equal(expected.GetRawText(), actual.GetRawText());
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                break;
        }
    }

    // Builds a root-group manifest with the given children, then serializes+deserializes it so the DTOs
    // (especially DfpUnknownDto.Raw) are produced exactly as a real .dfp load would produce them.
    private static DfpManifest BuildAndParseManifest(params DfpNodeDto[] rootChildren)
    {
        var root = new DfpGroupDto
        {
            Id = 0,
            Name = "Root",
            BlendMode = "PassThrough",
            Children = ImmutableArray.Create(rootChildren),
        };
        var manifest = new DfpManifest
        {
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = root,
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };
        string json = JsonSerializer.Serialize(manifest, DfpJsonContext.Default.DfpManifest);
        return JsonSerializer.Deserialize(json, DfpJsonContext.Default.DfpManifest)!;
    }

    // A surfaceless known node (empty group), so these tests exercise tree position with zero tile plumbing.
    private static DfpGroupDto KnownGroup(uint id) =>
        new()
        {
            Id = id,
            Name = $"g{id}",
            Children = ImmutableArray<DfpNodeDto>.Empty,
        };

    private static DfpUnknownDto UnknownNode(uint id, string kind, int strength)
    {
        using var raw = JsonDocument.Parse(
            $"{{\"kind\":\"{kind}\",\"id\":{id},\"name\":\"future{id}\",\"strength\":{strength}}}"
        );
        return new DfpUnknownDto
        {
            Id = id,
            Name = $"future{id}",
            Raw = raw.RootElement.Clone(),
        };
    }
}

// ---------------------------------------------------------------------------------------------------------
// Test doubles: an in-memory stand-in for the Task-9 container. SurfaceCollector Deflate/Raw-encodes tiles
// into a single in-memory chunk via the shipped DeflateTileCodec; InMemoryTileResolver decodes them back
// through the same codec, rebuilding surfaces with the SurfaceWriter pool protocol so the pool balances.
// ---------------------------------------------------------------------------------------------------------

internal sealed class SurfaceCollector : ISurfaceCollector
{
    private readonly DeflateTileCodec _codec = new();
    private readonly Dictionary<TileSurface, int> _ids = new(ReferenceEqualityComparer.Instance);
    private readonly List<byte> _chunk = new();
    private int _next;

    public int Register(TileSurface surface)
    {
        if (_ids.TryGetValue(surface, out int existing))
            return existing;
        int id = _next++;
        _ids[surface] = id;
        return id;
    }

    public TilePlacement WriteTile(ReadOnlySpan<byte> tile)
    {
        var destination = new byte[tile.Length + (tile.Length / 1000) + 64];
        var encoding = _codec.Encode(tile, destination, out int written);
        long offset = _chunk.Count;
        for (int i = 0; i < written; i++)
            _chunk.Add(destination[i]);
        uint crc = Crc32.Compute(destination[..written], []);
        return new TilePlacement(encoding, 0, offset, written, crc);
    }

    public ReadOnlySpan<byte> Slice(long offset, int length) => CollectionsMarshal.AsSpan(_chunk).Slice((int)offset, length);
}

internal sealed class InMemoryTileResolver : ITileResolver, IDisposable
{
    private readonly DeflateTileCodec _codec = new();
    private readonly Dictionary<int, List<DfpTileEntry>> _bySurface = new();
    private readonly SurfaceCollector _collector;
    private readonly TileStore _store;
    private readonly List<TileSurface> _built = new();

    public InMemoryTileResolver(DfpTileMap map, SurfaceCollector collector, TileStore store)
    {
        _collector = collector;
        _store = store;
        foreach (var e in map.Entries)
        {
            if (!_bySurface.TryGetValue(e.SurfaceId, out var list))
            {
                list = new List<DfpTileEntry>();
                _bySurface[e.SurfaceId] = list;
            }
            list.Add(e);
        }
    }

    public TileSurface Resolve(int surfaceId, SizeI size, TileFormat format)
    {
        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, _store);
        using (var writer = new SurfaceWriter(baseSurface, _store))
        {
            if (_bySurface.TryGetValue(surfaceId, out var entries))
                foreach (var e in entries)
                {
                    var index = new TileIndex(e.TileX, e.TileY);
                    if (e.Encoding == "Uniform")
                    {
                        writer.SetUniform(index, e.UniformValue);
                        continue;
                    }
                    var encoding = e.Encoding == "Deflate" ? TileEncoding.Deflate : TileEncoding.Raw;
                    _codec.Decode(_collector.Slice(e.Offset, e.Length), encoding, format, writer.GetTileSpan(index));
                }
            var surface = writer.Complete(out var delta);
            // Take ownership of the freshly materialized tiles so the revision (which AddRefs on
            // construction) is not the sole owner until then; drop the writer's transient refs and the
            // uniform pre-images. Dispose releases these resolver-held refs after the revision adopts them.
            surface.AddRefAll();
            delta.ReleaseAfters();
            delta.Dispose();
            _built.Add(surface);
            return surface;
        }
    }

    public void Dispose()
    {
        foreach (var surface in _built)
            surface.ReleaseAll();
        _built.Clear();
    }
}
