using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using Xunit;
using EngineCrc32 = Darkraise.IO.Crc32;

namespace Darkraise.Imaging.Tests.Formats;

// The container round-trip (Task 10): DfpWriter -> bytes -> DfpReader -> Document. The serializer's
// manifest<->revision mapping is covered by DocumentSerializerTests; these tests own the CONTAINER seam —
// zip layout, the hardening funnel over untrusted input, the reconstructed document's identity (including
// the unknown-node sidecar and the layer-id allocator seed), and pool balance across open/close.
public sealed class DfpRoundTripTests
{
    // ---- round-trip --------------------------------------------------------------------------------------

    [Fact]
    public async Task SaveThenLoad_IsPixelAndStructureIdentical()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        try
        {
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);
            var rebuilt = result.Document.CurrentRevision;

            Assert.Equal(revision.CanvasSize, rebuilt.CanvasSize);
            Assert.Equal(revision.Root.Children.Length, rebuilt.Root.Children.Length);
            Assert.Empty(result.Warnings);

            // Pixel-exact tile round-trip on the painted layer.
            using var a = ((RasterLayer)revision.Root.Children[1]).Surface.ReadTile(new TileIndex(0, 0));
            using var b = ((RasterLayer)rebuilt.Root.Children[1]).Surface.ReadTile(new TileIndex(0, 0));
            Assert.True(a.Pixels.SequenceEqual(b.Pixels));
        }
        finally
        {
            revision.Release();
        }
    }

    [Theory]
    [InlineData(ColorDepth.Bpc8)]
    [InlineData(ColorDepth.Bpc16)]
    public async Task KitchenSink_SaveThenLoad_RoundTripsEveryMember(ColorDepth depth)
    {
        var (store, revision) = TestDocs.KitchenSink(depth);
        try
        {
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);
            var rebuilt = result.Document.CurrentRevision;
            Assert.Empty(result.Warnings);

            // Document-level members.
            Assert.Equal(revision.CanvasSize, rebuilt.CanvasSize);
            Assert.Equal(revision.Ppi, rebuilt.Ppi);
            Assert.Equal(depth, rebuilt.Depth);
            Assert.Equal(revision.Profile, rebuilt.Profile);
            Assert.Equal(revision.Guides.Length, rebuilt.Guides.Length);
            Assert.Equal(100.5, rebuilt.Guides[0].Position);
            Assert.Single(rebuilt.AlphaChannels);
            Assert.Equal("Spot", rebuilt.AlphaChannels[0].Name);

            // Mask (with offset), effects, locks.
            var bg = Assert.IsType<RasterLayer>(rebuilt.Root.Children[0]);
            Assert.NotNull(bg.Mask);
            Assert.Equal(new PointI(5, 7), bg.Mask!.Offset);
            Assert.Equal((byte)200, bg.Mask.DefaultValue);
            Assert.Equal(3, bg.Effects.Count);
            Assert.Equal(LayerLocks.Transparency | LayerLocks.Position, bg.Locks);

            // Every node kind.
            var grp = Assert.IsType<GroupLayer>(rebuilt.Root.Children[1]);
            Assert.Equal(0.5f, grp.Opacity);
            Assert.True(grp.ClipsToBelow);
            var txt = Assert.IsType<TextLayer>(grp.Children[0]);
            Assert.Equal("Hello runs", txt.Content.Text);
            Assert.Equal(2, txt.Content.Runs.Length); // text runs
            var shp = Assert.IsType<ShapeLayer>(grp.Children[1]);
            Assert.IsType<GradientPaint>(shp.Content.Stroke!.Paint); // shape gradient
            Assert.IsType<AdjustmentLayer>(grp.Children[2]);
            Assert.IsType<FillLayer>(rebuilt.Root.Children[2]);
            Assert.IsType<PlacedLayer>(rebuilt.Root.Children[3]);
            Assert.IsType<LinkedLayer>(rebuilt.Root.Children[4]);
            Assert.IsType<LiveFilterLayer>(rebuilt.Root.Children[5]);

            // The MOVED sub-canvas layer: offset + smaller-than-canvas surface resolved at ITS recorded
            // size from the surface table (the Task-8 per-surface dims fix), not inflated to canvas size.
            var moved = Assert.IsType<RasterLayer>(rebuilt.Root.Children[6]);
            Assert.Equal(new PointI(100, 50), moved.Offset);
            Assert.Equal(new SizeI(300, 200), moved.Surface.Size);

            // Pixel-exact on the moved surface (it was painted 0x22 in tile 0,0).
            var movedSource = (RasterLayer)revision.Root.Children[6];
            using var expected = movedSource.Surface.ReadTile(new TileIndex(0, 0));
            using var actual = moved.Surface.ReadTile(new TileIndex(0, 0));
            Assert.True(expected.Pixels.SequenceEqual(actual.Pixels));
        }
        finally
        {
            revision.Release();
        }
    }

    // FR-DOC-12 through the real container: a placed layer's source pixels ride the chunk stream and its
    // placement matrix rides the manifest, so a save/load cycle cannot quietly discard either.
    [Fact]
    public async Task SaveThenLoad_PreservesPlacedSourcePixelsAndMatrix()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(512, 512);
        var deltas = new List<TileDeltaSet>();
        var source = TestDocs.Paint(store, new SizeI(300, 200), TileFormat.Bgra8, 0x6D, deltas);
        var transform = new Matrix3x2D(0.25, 0, 0, 0.5, 30, 40);
        var root = GroupLayer
            .NewRoot(canvas)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    new PlacedLayer(TestDocs.Common(1, "placed"), new PlacedContent { Source = source, Transform = transform })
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
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);
            var placed = Assert.IsType<PlacedLayer>(result.Document.CurrentRevision.Root.Children[0]);
            Assert.Equal(transform, placed.Content.Transform);
            Assert.NotNull(placed.Content.Source);
            Assert.Equal(new SizeI(300, 200), placed.Content.Source!.Size);

            using var expected = source.ReadTile(new TileIndex(0, 0));
            using var actual = placed.Content.Source!.ReadTile(new TileIndex(0, 0));
            Assert.True(expected.Pixels.SequenceEqual(actual.Pixels));
        }
        finally
        {
            revision.Release();
        }
    }

    // A placed source is NOT required to share the document's depth — PlacedParametricContent converts
    // between the two while compositing — so the read side must resolve each surface at the depth recorded
    // for it rather than at the document's. Resolved document-wide, the 8-bit source below decodes into a
    // buffer sized for 16 bits and the file does not open at all. The 16-bit raster beside it keeps the
    // assertion honest: the reader has to pick per surface, not pick one format for the whole file.
    [Fact]
    public async Task SaveThenLoad_PreservesAPlacedSourceAuthoredAtAnotherDepth()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var canvas = new SizeI(512, 512);
        var deltas = new List<TileDeltaSet>();
        var wide = TestDocs.Paint(store, canvas, TileFormat.Bgra16, 0x3C, deltas);
        var source = TestDocs.Paint(store, new SizeI(300, 200), TileFormat.Bgra8, 0x6D, deltas);
        var transform = new Matrix3x2D(0.25, 0, 0, 0.5, 30, 40);
        var root = GroupLayer
            .NewRoot(canvas)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    new RasterLayer(TestDocs.Common(1, "wide"), wide, new PointI(0, 0)),
                    new PlacedLayer(TestDocs.Common(2, "placed"), new PlacedContent { Source = source, Transform = transform })
                )
            );
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc16,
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
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);
            var rebuilt = result.Document.CurrentRevision;

            var rebuiltWide = Assert.IsType<RasterLayer>(rebuilt.Root.Children[0]);
            Assert.Equal(TileFormat.Bgra16, rebuiltWide.Surface.Format);
            using var expectedWide = wide.ReadTile(new TileIndex(0, 0));
            using var actualWide = rebuiltWide.Surface.ReadTile(new TileIndex(0, 0));
            Assert.True(expectedWide.Pixels.SequenceEqual(actualWide.Pixels));

            var placed = Assert.IsType<PlacedLayer>(rebuilt.Root.Children[1]);
            Assert.Equal(transform, placed.Content.Transform);
            Assert.NotNull(placed.Content.Source);
            Assert.Equal(TileFormat.Bgra8, placed.Content.Source!.Format);
            Assert.Equal(new SizeI(300, 200), placed.Content.Source!.Size);
            using var expected = source.ReadTile(new TileIndex(0, 0));
            using var actual = placed.Content.Source!.ReadTile(new TileIndex(0, 0));
            Assert.True(expected.Pixels.SequenceEqual(actual.Pixels));
        }
        finally
        {
            revision.Release();
        }
    }

    // ---- versioning / hardening --------------------------------------------------------------------------

    [Fact]
    public async Task Read_RejectsNewerMinReader()
    {
        using var ms = TestDocs.DfpBytesWithMinReader(3);
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<UnsupportedFormatVersionException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
        Assert.Equal(3, ex.FileMinReader);
        Assert.Equal(2, ex.ReaderSupports);
    }

    [Fact]
    public async Task Read_RejectsF32PixelDepth()
    {
        using var ms = BuildDfp(MinimalManifest(pixelDepth: "F32"));
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<UnsupportedFormatVersionException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    // The manifest cap must fire on the DECLARED entry size before a single byte is parsed.
    [Fact]
    public async Task Read_RejectsOversizedManifest_BeforeParse()
    {
        using var ms = BuildDfpWithRawManifest(OversizedManifestBytes());
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
        // "cap" distinguishes the pre-parse rejection from a downstream JSON-parse failure, which would
        // mean the bomb was fully materialized first.
        Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // The .NET ZipArchive gotcha: entry.Length is the central directory's DECLARED uncompressed size and
    // is attacker-controlled, so a container can UNDER-declare a manifest to slip past a declared-size
    // check. .NET bounds the inflate at that declared size, so the manifest then arrives truncated rather
    // than as a bomb — either way the outcome must be a typed rejection, never a crash or an unbounded read.
    [Fact]
    public async Task Read_ForgedUnderDeclaredManifest_IsTypedRejection_NotABomb()
    {
        byte[] honest = ReadAllBytes(BuildDfpWithRawManifest(OversizedManifestBytes()));
        byte[] forged = ForgeManifestUncompressedSize(honest, lie: 64);
        Assert.NotEqual(honest, forged); // the forge actually landed on the size fields
        using var ms = new MemoryStream(forged);
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    // The counted read is the authoritative cap and must not rest on any length the container declared:
    // a source that outruns its claim still stops AT the cap rather than being drained into memory. This
    // is what keeps the manifest guard sound independently of ZipArchive's own truncation behaviour.
    [Fact]
    public void ReadCapped_StopsAtCap_WhenSourceOutrunsItsDeclaredSize()
    {
        using var endless = new EndlessStream();

        var ex = Assert.Throws<MalformedFileException>(() => DfpReader.ReadCapped(endless, cap: 4096, "manifest.json"));

        Assert.Contains("cap", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(
            endless.BytesServed <= 4096 + (64 * 1024),
            $"the read drained {endless.BytesServed} bytes past a 4096-byte cap"
        );
    }

    [Fact]
    public async Task Read_RejectsMissingMimetype()
    {
        using var ms = BuildDfp(MinimalManifest(), mimetype: null);
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Read_RejectsWrongMimetype()
    {
        using var ms = BuildDfp(MinimalManifest(), mimetype: "application/zip");
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Read_RejectsMissingManifest()
    {
        using var ms = BuildDfp(manifest: null);
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Read_RejectsMalformedManifestJson()
    {
        using var ms = BuildDfpWithRawManifest(Encoding.UTF8.GetBytes("{ this is not json"));
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    // A garbage enum token in the manifest must surface as a typed MalformedFileException, never the raw
    // ArgumentException that Enum.Parse throws inside the mapping layer.
    [Fact]
    public async Task Read_RejectsGarbageEnumToken_AsTypedMalformed()
    {
        var manifest = MinimalManifest() with { Canvas = new DfpCanvas(64, 64, 72, "NotADepth", "Rgb", "U8", "sRGB") };
        using var ms = BuildDfp(manifest);
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task Read_RejectsTruncatedZip()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            byte[] full = ReadAllBytes(WriteDoc(store, revision));
            using var ms = new MemoryStream(full.AsSpan(0, full.Length / 2).ToArray());
            await using var engine = NewEngine();

            await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
            );
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task Read_RejectsCorruptTileCrc()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            DfpManifest manifest;
            byte[] chunk;
            using (var written = WriteDoc(store, revision))
            using (var zip = new ZipArchive(written, ZipArchiveMode.Read))
            {
                manifest = ReadManifest(zip);
                chunk = ReadAll(zip.GetEntry("tiles/000001.bin")!);
            }

            // Flip a byte inside the stored tile payload: the recorded crc32 no longer matches.
            chunk[FirstNonUniformOffset(manifest)] ^= 0xFF;

            using var ms = BuildDfp(manifest, tiles: [("tiles/000001.bin", chunk)]);
            await using var engine = NewEngine();

            var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
            );
            Assert.Contains("crc", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task Read_RejectsMissingTileChunk()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            DfpManifest manifest;
            using (var written = WriteDoc(store, revision))
            using (var zip = new ZipArchive(written, ZipArchiveMode.Read))
                manifest = ReadManifest(zip);

            // The manifest's tile map points at tiles/000001.bin, which this container omits.
            using var ms = BuildDfp(manifest);
            await using var engine = NewEngine();

            await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
            );
        }
        finally
        {
            revision.Release();
        }
    }

    // A tile whose (offset,length) runs past the end of its chunk must fail closed, not slice out of range.
    [Fact]
    public async Task Read_RejectsTileSliceOutsideChunk()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            DfpManifest manifest;
            byte[] chunk;
            using (var written = WriteDoc(store, revision))
            using (var zip = new ZipArchive(written, ZipArchiveMode.Read))
            {
                manifest = ReadManifest(zip);
                chunk = ReadAll(zip.GetEntry("tiles/000001.bin")!);
            }

            var entries = manifest.TileMap.Entries.ToBuilder();
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Encoding != "Uniform")
                {
                    entries[i] = entries[i] with { Offset = chunk.Length - 2, Length = 4096 };
                    break;
                }
            var poisoned = manifest with { TileMap = new DfpTileMap(entries.ToImmutable()) };

            using var ms = BuildDfp(poisoned, tiles: [("tiles/000001.bin", chunk)]);
            await using var engine = NewEngine();

            await Assert.ThrowsAsync<MalformedFileException>(async () =>
                await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
            );
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task Read_RejectsOversizedDeclaredSurface()
    {
        var manifest = MinimalManifest() with
        {
            Surfaces = ImmutableArray.Create(new DfpSurfaceDto(0, int.MaxValue, int.MaxValue, "Bgra8")),
        };
        using var ms = BuildDfp(manifest);
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    // The MaxLayers cap must fire on the manifest's DTO NODE COUNT — before FromManifest builds the live
    // LayerNode tree — because node count is not a declared header field the way width/height are. A
    // hostile file that stays comfortably under the 64 MiB manifest-bytes cap can still declare millions of
    // tiny sibling nodes, handing the engine a document every command path assumes is capped at MaxLayers.
    [Fact]
    public async Task Read_AcceptsManifestAtExactlyMaxLayers()
    {
        using var ms = BuildDfp(ManifestWithNodeCount(DocumentLimits.MaxLayers));
        await using var engine = NewEngine();

        var doc = (await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)).Document;
        Assert.Equal(DocumentLimits.MaxLayers, doc.CurrentRevision.NodeCount);
    }

    [Fact]
    public async Task Read_RejectsManifestOneNodeOverMaxLayers()
    {
        using var ms = BuildDfp(ManifestWithNodeCount(DocumentLimits.MaxLayers + 1));
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<MalformedFileException>(async () =>
            await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
        Assert.Contains("layer", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ---- unknown-node sidecar ---------------------------------------------------------------------------

    // The end-to-end forward-compat promise: an unknown node written into a .dfp is RE-CAPTURED on load,
    // rides the Document across an edit, and is re-emitted on the next save — surviving BOTH cycles.
    [Fact]
    public async Task LoadEditSaveLoad_PreservesUnknownNode_AcrossBothCycles()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            var sidecar = SidecarWith(revision.Root.Id.Value, id: 9001, marker: "DOUBLE_CYCLE");

            // Cycle 1: write with the unknown node, then read it back.
            using var first = WriteDoc(store, revision, sidecar);
            await using var engine = NewEngine();
            var opened = await new DfpReader().ReadAsync(first, engine, null, TestContext.Current.CancellationToken);
            var doc = opened.Document;

            // The reader RE-CAPTURED the unknown node onto the document (this is what makes cycle 2 work).
            Assert.NotNull(doc.UnknownNodes);
            var entry = Assert.Single(doc.UnknownNodes!.Entries);
            Assert.Equal(9001u, entry.Node.Id);
            Assert.Contains(opened.Warnings, w => w.Kind == ImportWarningKind.UnknownLayerKind);

            // Edit: duplicate a layer so the tree genuinely changes between the two cycles.
            var edit = await doc.ExecuteAsync(
                new DuplicateLayersCommand(ImmutableArray.Create(new LayerId(2))),
                ct: TestContext.Current.CancellationToken
            );
            Assert.True(edit.Succeeded);

            // Cycle 2: save the edited document carrying its sidecar, then read again.
            using var second = WriteDoc(store, doc.CurrentRevision, doc.UnknownNodes);
            var reopened = await new DfpReader().ReadAsync(second, engine, null, TestContext.Current.CancellationToken);

            var survived = Assert.Single(reopened.Document.UnknownNodes!.Entries);
            Assert.Equal(9001u, survived.Node.Id);
            Assert.True(survived.Node.Raw.TryGetProperty("marker", out var marker));
            Assert.Equal("DOUBLE_CYCLE", marker.GetString());
        }
        finally
        {
            revision.Release();
        }
    }

    // The ID-COLLISION MANDATE: the sidecar's nodes are absent from the live tree, so the layer-id
    // allocator must be seeded above BOTH the live-tree max and every preserved unknown-node id — or a
    // later edit would mint an id that collides with the unknown node when it is spliced back at save.
    [Fact]
    public async Task Read_SeedsLayerIdAllocator_AboveSidecarUnknownNodeIds()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            // Live tree ids are 0 (root), 1, 2 — all far BELOW the unknown node's 9001.
            var sidecar = SidecarWith(revision.Root.Id.Value, id: 9001, marker: "COLLIDE");
            using var ms = WriteDoc(store, revision, sidecar);
            await using var engine = NewEngine();

            var doc = (await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)).Document;

            // Adding a layer must allocate ABOVE the dropped unknown node, not collide with it.
            var result = await doc.ExecuteAsync(
                new DuplicateLayersCommand(ImmutableArray.Create(new LayerId(2))),
                ct: TestContext.Current.CancellationToken
            );
            Assert.True(result.Succeeded);

            uint added = HighestId(doc.CurrentRevision.Root);
            Assert.True(added > 9001u, $"allocated layer id {added} collides with unknown node 9001");
        }
        finally
        {
            revision.Release();
        }
    }

    // ---- develop-source checks ---------------------------------------------------------------------------

    /// <summary>
    /// The develop SOURCE FILE check's own warning, told apart from the section reader's by the fact
    /// that only this one names the path.
    ///
    /// <para>⚠ Matching on <see cref="ImportWarningKind"/> alone stopped being enough at v0.23. The
    /// reader now rebuilds a raw develop section rather than skipping it, and raises
    /// DevelopSourceMissing for any section it cannot rebuild -- which every fixture in this group is,
    /// since ManifestWithDevelop embeds no pixels. A kind-only assertion here therefore passes on the
    /// section reader's warning whether or not the file check said anything at all, which is a test
    /// that cannot fail. Measured: deleting the file check's Missing warning outright left the whole
    /// engine suite green.</para>
    /// </summary>
    private static bool NamesTheSourceFile(ImportWarning warning, string path) =>
        warning.Message.Contains(path, StringComparison.Ordinal);

    [Fact]
    public async Task Read_DevelopSourceMissing_Warns_AndDocumentStillOpens()
    {
        string gone = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-absent-{Guid.NewGuid():N}.cr2");
        using var ms = BuildDfp(ManifestWithDevelop(gone, Sha256Hex("whatever"u8.ToArray())));
        await using var engine = NewEngine();

        var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);

        Assert.Contains(result.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceMissing && NamesTheSourceFile(w, gone));
        // The document still opens fully from the baked base layer.
        Assert.NotNull(result.Document.CurrentRevision);
    }

    [Fact]
    public async Task Read_DevelopSourceChanged_Warns_AndDocumentStillOpens()
    {
        string path = NewTempFile("the pixels changed since save"u8.ToArray());
        try
        {
            // The manifest records the SHA of different content, so the on-disk file reads as changed.
            using var ms = BuildDfp(ManifestWithDevelop(path, Sha256Hex("original content"u8.ToArray())));
            await using var engine = NewEngine();

            var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);

            Assert.Contains(result.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceChanged);
            Assert.NotNull(result.Document.CurrentRevision);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Read_DevelopSourceIntact_DoesNotWarn()
    {
        byte[] content = "pristine raw bytes"u8.ToArray();
        string path = NewTempFile(content);
        try
        {
            using var ms = BuildDfp(ManifestWithDevelop(path, Sha256Hex(content)));
            await using var engine = NewEngine();

            var result = await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken);

            // What this test owns is the source FILE check: the bytes are on disk and hash to what the
            // manifest recorded, so it must say nothing -- neither missing nor changed. Scoped by
            // NamesTheSourceFile, because the section reader raises DevelopSourceMissing for this
            // fixture regardless (it embeds no pixels), and an unscoped assertion here would be
            // asserting that the READER stayed quiet, which is a different and untrue claim.
            Assert.DoesNotContain(
                result.Warnings,
                w =>
                    (w.Kind == ImportWarningKind.DevelopSourceMissing || w.Kind == ImportWarningKind.DevelopSourceChanged)
                    && NamesTheSourceFile(w, path)
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Each of these used to reach the mapping as a null its types deny, or to escape the reader as the BCL's own exception.
    [Theory]
    [InlineData("\"canvas\":", "\"canvas\":null,\"was\":")]
    [InlineData("\"colorDepth\":\"Bpc8\",", "")]
    [InlineData("\"profileRef\":", "\"profileRef\":null,\"was\":")]
    [InlineData("\"tileMap\":", "\"tileMap\":null,\"was\":")]
    [InlineData("\"entries\":[]", "\"entries\":[null]")]
    [InlineData("\"children\":[]", "\"children\":[null]")]
    [InlineData("\"kind\":\"group\"", "\"kind\":\"raster\"")]
    [InlineData("\"kind\":\"group\"", "\"kind\":\"fromTheFuture\"")]
    public async Task Read_AManifestThatLacksAPart_IsMalformed(string part, string damaged)
    {
        string json = JsonSerializer.Serialize(MinimalManifest(), DfpJsonContext.Default.DfpManifest);
        Assert.Contains(part, json, StringComparison.Ordinal);
        using var whole = BuildDfpWithRawManifest(Encoding.UTF8.GetBytes(json));
        using var ms = BuildDfpWithRawManifest(Encoding.UTF8.GetBytes(json.Replace(part, damaged, StringComparison.Ordinal)));
        await using var engine = NewEngine();

        await new DfpReader().ReadAsync(whole, engine, null, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<MalformedFileException>(() =>
            new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
    }

    // A document may name any path. A device has no length and no end, and reading a pipe waits for a writer.
    [Fact]
    public async Task Read_DevelopSourceThatIsADevice_IsNotRead()
    {
        if (OperatingSystem.IsWindows())
            return;
        await using var engine = NewEngine();
        foreach (string sha in new[] { Sha256Hex("anything"u8.ToArray()), "" })
        {
            using var ms = BuildDfp(ManifestWithDevelop("/dev/zero", sha));

            var result = await new DfpReader()
                .ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

            Assert.Contains(
                result.Warnings,
                w => w.Kind == ImportWarningKind.DevelopSourceChanged && NamesTheSourceFile(w, "/dev/zero")
            );
        }
    }

    // ---- crc32 -------------------------------------------------------------------------------------------

    // IEEE 802.3 known vector. The engine Crc32 is what stamps and verifies every tile, and the writer
    // tests compare against a test-local implementation — so this pins the engine's own output to the
    // standard rather than to a sibling reimplementation of the same idea.
    [Fact]
    public async Task Crc32_MatchesIeeeKnownVector()
    {
        Assert.Equal(0xCBF43926u, EngineCrc32.Compute("123456789"u8));
        Assert.Equal(0u, EngineCrc32.Compute(ReadOnlySpan<byte>.Empty));
    }

    // ---- lifecycle ---------------------------------------------------------------------------------------

    [Fact]
    public async Task OpenThenClose_IsPoolBalanced()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            long before = engine.Store.Pool.ResidentBytes;
            var doc = (await new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)).Document;
            Assert.True(engine.Store.Pool.ResidentBytes > before, "open must materialize tiles");

            await engine.Documents.CloseAsync(doc.Id);

            // Every tile the open rented is released: the reconstructed revision entered the document
            // through the sanctioned AddRef -> ReleaseAfters -> Dispose handoff, so close returns to baseline.
            Assert.Equal(before, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task Read_RegistersDocument_AndReportsProgress()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 512);
        try
        {
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();
            var reports = new List<OperationProgress>();

            var doc = (
                await new DfpReader().ReadAsync(
                    ms,
                    engine,
                    new SynchronousProgress(reports.Add),
                    TestContext.Current.CancellationToken
                )
            ).Document;

            Assert.NotEmpty(reports);
            Assert.Contains(engine.Documents.OpenDocuments, d => d.Id == doc.Id);
        }
        finally
        {
            revision.Release();
        }
    }

    // ---- helpers -----------------------------------------------------------------------------------------

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static MemoryStream WriteDoc(TileStore store, DocumentRevision revision, DfpUnknownNodeSidecar? sidecar = null)
    {
        var ms = new MemoryStream();
        new DfpWriter(store, new ColorEngine(), TestEngines.Text).Write(
            ms,
            revision,
            new DfpSaveOptions(),
            sidecar,
            progress: null,
            CancellationToken.None
        );
        ms.Position = 0;
        return ms;
    }

    private static DfpManifest MinimalManifest(int minReader = 1, string pixelDepth = "U8") =>
        new()
        {
            MinReader = minReader,
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", pixelDepth, "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children = ImmutableArray<DfpNodeDto>.Empty,
            },
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };

    // A manifest whose root has (totalNodes - 1) childless-group siblings, so the DTO tree's total node
    // count (root + children) is exactly totalNodes. Children are groups rather than raster/etc. layers so
    // the manifest needs no tile map entries or surface table rows to otherwise be well-formed.
    private static DfpManifest ManifestWithNodeCount(int totalNodes)
    {
        var children = ImmutableArray.CreateBuilder<DfpNodeDto>(totalNodes - 1);
        for (int i = 0; i < totalNodes - 1; i++)
            children.Add(
                new DfpGroupDto
                {
                    Id = (uint)(i + 1),
                    Name = $"n{i}",
                    BlendMode = "Normal",
                }
            );
        return MinimalManifest() with
        {
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children = children.ToImmutable(),
            },
        };
    }

    private static DfpManifest ManifestWithDevelop(string sourcePath, string sha256)
    {
        using var parameters = JsonDocument.Parse("{\"exposure\":0.25}");
        return MinimalManifest() with
        {
            Develop = new DfpDevelopDto(
                parameters.RootElement.Clone(),
                new DfpDevelopSourceDto("raw", sourcePath, sha256, EmbeddedSurfaceId: null),
                BaseLayerId: 1,
                SchemaVersion: 1
            ),
        };
    }

    private static DfpUnknownNodeSidecar SidecarWith(uint parentId, uint id, string marker)
    {
        using var raw = JsonDocument.Parse($"{{\"kind\":\"futureFilter\",\"id\":{id},\"marker\":\"{marker}\"}}");
        return new DfpUnknownNodeSidecar
        {
            Entries = ImmutableArray.Create(
                new DfpUnknownNodeEntry(parentId, 0, new DfpUnknownDto { Id = id, Raw = raw.RootElement.Clone() })
            ),
        };
    }

    private static MemoryStream BuildDfp(
        DfpManifest? manifest,
        string? mimetype = "application/x-darkfoto",
        (string Name, byte[] Bytes)[]? tiles = null
    )
    {
        byte[]? json = null;
        if (manifest is not null)
        {
            using var buffer = new MemoryStream();
            JsonSerializer.Serialize(buffer, manifest, DfpJsonContext.Default.DfpManifest);
            json = buffer.ToArray();
        }
        return BuildDfpWithRawManifest(json, mimetype, tiles);
    }

    private static MemoryStream BuildDfpWithRawManifest(
        byte[]? manifestBytes,
        string? mimetype = "application/x-darkfoto",
        (string Name, byte[] Bytes)[]? tiles = null
    )
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (mimetype is not null)
            {
                using var e = zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open();
                e.Write(Encoding.ASCII.GetBytes(mimetype));
            }
            if (manifestBytes is not null)
            {
                using var e = zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open();
                e.Write(manifestBytes);
            }
            if (tiles is not null)
                foreach (var (name, bytes) in tiles)
                {
                    using var e = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    e.Write(bytes);
                }
        }
        ms.Position = 0;
        return ms;
    }

    // Valid-shaped JSON just over the 64 MiB cap, made of one enormous whitespace-padded run so the zip
    // entry stays small while its uncompressed size blows the cap.
    private static byte[] OversizedManifestBytes()
    {
        int size = (int)Darkraise.Imaging.Formats.Hardening.FormatCaps.ManifestBytes + 1024;
        var bytes = new byte[size];
        Array.Fill(bytes, (byte)' ');
        bytes[0] = (byte)'{';
        bytes[^1] = (byte)'}';
        return bytes;
    }

    // Rewrites manifest.json's uncompressed-size field (local header + central directory) to a small lie,
    // simulating a hostile container that under-declares its manifest to slip past a declared-size check.
    private static byte[] ForgeManifestUncompressedSize(byte[] zip, uint lie)
    {
        var forged = (byte[])zip.Clone();
        for (int i = 0; i + 30 <= forged.Length; i++)
        {
            uint sig = BitConverter.ToUInt32(forged, i);
            if (sig == 0x04034B50u) // local file header: uncompressed size at +22
                PatchIfManifest(forged, nameAt: i + 30, sizeAt: i + 22, lie);
            else if (sig == 0x02014B50u) // central directory header: uncompressed size at +24
                PatchIfManifest(forged, nameAt: i + 46, sizeAt: i + 24, lie);
        }
        return forged;
    }

    private static void PatchIfManifest(byte[] zip, int nameAt, int sizeAt, uint lie)
    {
        const string Target = "manifest.json";
        if (nameAt + Target.Length > zip.Length)
            return;
        if (Encoding.ASCII.GetString(zip, nameAt, Target.Length) != Target)
            return;
        BitConverter.TryWriteBytes(zip.AsSpan(sizeAt, 4), lie);
    }

    private static int FirstNonUniformOffset(DfpManifest manifest)
    {
        foreach (var e in manifest.TileMap.Entries)
            if (e.Encoding != "Uniform")
                return (int)e.Offset;
        throw new InvalidOperationException("the document has no stored tile to corrupt");
    }

    private static uint HighestId(LayerNode node)
    {
        uint max = node.Id.Value;
        if (node is GroupLayer g)
            foreach (var c in g.Children)
                max = Math.Max(max, HighestId(c));
        return max;
    }

    private static string Sha256Hex(byte[] content) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();

    private static string NewTempFile(byte[] content)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-src-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, content);
        return path;
    }

    private static DfpManifest ReadManifest(ZipArchive zip)
    {
        using var s = zip.GetEntry("manifest.json")!.Open();
        return JsonSerializer.Deserialize(s, DfpJsonContext.Default.DfpManifest)!;
    }

    private static byte[] ReadAll(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static byte[] ReadAllBytes(MemoryStream ms)
    {
        using (ms)
            return ms.ToArray();
    }

    private sealed class SynchronousProgress(Action<OperationProgress> sink) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => sink(value);
    }

    // Serves bytes forever: stands in for a source whose real output outruns whatever length the
    // container declared for it.
    private sealed class EndlessStream : Stream
    {
        public long BytesServed { get; private set; }

        // A reader that ignores its cap would otherwise read until memory runs out: past 16 MiB the test fails instead.
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (BytesServed > 16 * 1024 * 1024)
                throw new InvalidOperationException("read past the cap");
            Array.Clear(buffer, offset, count);
            BytesServed += count;
            return count;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
