using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

/// <summary>
/// Builds a <see cref="TileStore"/> plus <see cref="Compositor"/> over a chosen composite provider,
/// following the construction the existing compositor tests use.
/// </summary>
internal sealed class DevelopTestHarness : IDisposable
{
    private readonly TileStore _store;
    private readonly Compositor _compositor;
    private readonly DocumentRevision _revision;
    private readonly TileSurface? _source; // only set by the *Source factories, for CreateSourcePyramid
    private readonly Document? _document; // only set by the *Document factories
    private readonly EngineRuntime? _engine; // only set by the *Document factories, for save/open
    private readonly List<string> _tempFiles = [];
    private readonly List<Document> _reopened = [];
    private DevelopCompositeProvider? _provider;
    private bool _documentClosed;

    private DevelopTestHarness(
        TileStore store,
        DocumentRevision revision,
        Compositor compositor,
        TileSurface? source = null,
        Document? document = null,
        EngineRuntime? engine = null
    )
    {
        _store = store;
        _revision = revision;
        _compositor = compositor;
        _source = source;
        _document = document;
        _engine = engine;
    }

    public EngineRuntime Engine =>
        _engine ?? throw new InvalidOperationException("Harness has no engine runtime.");

    public DocumentRevision Revision => _revision;

    public TileStore Store => _store;

    public Document Document =>
        _document ?? throw new InvalidOperationException("Harness has no document.");

    /// <summary>The bottom-most layer of the harness document -- the develop base layer.</summary>
    public LayerId BaseLayerId => _revision.Root.Children[0].Id;

    /// <summary>The top-most layer of the harness document -- the one a develop commit must not touch.</summary>
    public LayerId TopLayerId => _revision.Root.Children[^1].Id;

    public TileSurface BaseSurface => Source;

    /// <summary>The base layer as it stands in the CURRENT revision, node identity included.</summary>
    public LayerNode BaseLayerNode() =>
        Document.CurrentRevision.FindLayer(BaseLayerId)
        ?? throw new InvalidOperationException("The base layer is no longer in the document.");

    public TileSurface BaseRasterSurface() => ((RasterLayer)BaseLayerNode()).Surface;

    /// <summary>
    /// The base layer's top-left pixel, packed BGRA. Read off the layer's own surface rather than the
    /// composite, so a layer above cannot mask a base-layer change (or fake one).
    /// </summary>
    public uint SampleBasePixel()
    {
        using var lease = BaseRasterSurface().ReadTile(new TileIndex(0, 0));
        return BinaryPrimitives.ReadUInt32LittleEndian(lease.Pixels);
    }

    /// <summary>Ruling 4: the one place the tests bind to whatever the real history API is.</summary>
    public int HistoryCount() => Document.History.Snapshot.Entries.Length;

    public async Task UndoAsync()
    {
        var result = await Document.History.UndoAsync(TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.Failure?.Message ?? "undo reported failure");
    }

    /// <summary>Exposure as the current revision carries it; no develop state at all reads as zero,
    /// which is what the defaults compile to.</summary>
    public double DevelopExposureEv() =>
        Document.CurrentRevision.Develop?.Parameters.Tone.ExposureEv ?? 0.0;

    /// <summary>
    /// Sets the base layer's locks through the shipped command, so the fixture reaches the state the
    /// same way the app does. Note this leaves the layer's SURFACE untouched, which is exactly why a
    /// develop commit must not read a lock change as an edit it is about to discard.
    /// </summary>
    public async Task SetBaseLayerLocksAsync(LayerLocks locks)
    {
        var result = await Document.ExecuteAsync(
            new SetLayerPropertiesCommand(BaseLayerId, new LayerPropertyChanges(Locks: locks)),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "setting the locks failed");
    }

    /// <summary>
    /// An edit that writes the base layer's own pixels, standing in for a brush stroke, a clone stamp
    /// or a gradient. What matters to a develop commit is only that the surface it finds there is no
    /// longer the one Develop captured, which every such edit produces.
    /// </summary>
    public async Task PaintOnTheBaseLayerAsync()
    {
        var result = await Document.ExecuteAsync(
            new PaintTheBaseLayerCommand(BaseLayerId),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "the paint stand-in failed");
    }

    /// <summary>Publishes <paramref name="geometry"/> onto the develop state as an ordinary command, so
    /// a test can reach a composed state before any editor command composes one.</summary>
    public async Task SetDevelopGeometryAsync(DevelopGeometry geometry)
    {
        var result = await Document.ExecuteAsync(
            new SetGeometryCommand(geometry),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "setting the geometry failed");
    }

    /// <summary>Moves the base layer without telling Develop, the shape an older build leaves.</summary>
    public async Task MoveBaseLayerToAsync(PointI offset)
    {
        var result = await Document.ExecuteAsync(
            new ReshapeBaseCommand(BaseLayerId, offset, null),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "moving the base failed");
    }

    /// <summary>Swaps the base layer's surface for a blank one of <paramref name="size"/> without telling
    /// Develop, the shape Image Size leaves.</summary>
    public async Task ReplaceBaseSurfaceAsync(SizeI size)
    {
        var result = await Document.ExecuteAsync(
            new ReshapeBaseCommand(BaseLayerId, null, size),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "replacing the base failed");
    }

    private sealed class SetGeometryCommand(DevelopGeometry geometry) : DocumentCommand
    {
        public override string DisplayName => "Set Geometry";

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            ctx.MarkWholeCanvas();
            return ctx.With(develop: ctx.Revision.Develop! with { Geometry = geometry });
        }
    }

    private sealed class ReshapeBaseCommand(LayerId id, PointI? offset, SizeI? size)
        : DocumentCommand
    {
        public override string DisplayName => "Reshape Base";

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            var layer = (RasterLayer)ctx.RequireLayer(id);
            var surface = size is { } s
                ? TileSurface.CreateUniform(s, layer.Surface.Format, Opaque(0x20), ctx.Store)
                : layer.Surface;
            ctx.MarkWholeCanvas();
            return ctx.With(
                root: TreeOps.Replace(
                    ctx.Revision.Root,
                    id,
                    layer
                        .WithSurface(surface, offset ?? layer.Offset)
                        .WithCommon(layer.Common with { ContentVersion = ctx.NextContentVersion() })
                )
            );
        }
    }

    private sealed class PaintTheBaseLayerCommand(LayerId id) : DocumentCommand
    {
        public override string DisplayName => "Paint";

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            var layer = (RasterLayer)ctx.RequireLayer(id);
            using var writer = ctx.OpenWriter(layer.Surface);
            writer.GetTileSpan(new TileIndex(0, 0)).Fill(0x7F);
            var painted = writer.Complete(out var delta);
            ctx.RecordDelta(delta);
            ctx.MarkWholeCanvas();
            return ctx.With(
                root: TreeOps.Replace(
                    ctx.Revision.Root,
                    id,
                    layer
                        .WithSurface(painted, layer.Offset)
                        .WithCommon(layer.Common with { ContentVersion = ctx.NextContentVersion() })
                )
            );
        }
    }

    /// <summary>One whole develop gesture: enter, scrub once, commit.</summary>
    public Task<CommandResult> CommitDevelopAsync(DevelopParameters parameters) =>
        CommitDevelopOnAsync(Document, parameters);

    /// <summary>
    /// The same gesture against any document, so a document REOPENED from a .dfp is developed through
    /// exactly the path the harness's own document takes rather than a second, subtly different one.
    /// </summary>
    public static async Task<CommandResult> CommitDevelopOnAsync(
        Document document,
        DevelopParameters parameters
    )
    {
        var ct = TestContext.Current.CancellationToken;
        await using var session = await document.BeginDevelopAsync(ct);
        await session.UpdateAsync(parameters, ct);
        var result = await session.CommitAsync(ct);
        Assert.True(
            result.Succeeded,
            result.Failure?.Message ?? "the develop commit reported failure"
        );
        return result;
    }

    // ---- .dfp persistence (Task 9) -----------------------------------------------------------------

    /// <summary>
    /// Adds one empty raster layer through the shipped command, so a reopened document can be edited
    /// the way the app edits it before being saved again.
    /// </summary>
    public static async Task AddEmptyLayerOnAsync(Document document, string name)
    {
        var result = await document.ExecuteAsync(
            new AddEmptyLayerCommand(name),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.Succeeded, result.Failure?.Message ?? "adding a layer failed");
    }

    /// <summary>A fresh temp path this harness deletes on dispose.</summary>
    public string TempDfpPath()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkfoto-develop-{Guid.NewGuid():N}.dfp");
        _tempFiles.Add(path);
        return path;
    }

    /// <summary>Saves through the shipped save path, so the test exercises the real writer.</summary>
    public Task SaveAsync(string path) => SaveAsync(Document, path);

    public async Task SaveAsync(Document document, string path)
    {
        var result = await Engine.Documents.SaveAsync(
            document,
            path,
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(result.BytesWritten > 0, "the save wrote no bytes");
    }

    /// <summary>
    /// Reopens a saved document through the shipped open path. The reopened document is tracked and
    /// closed by <see cref="Dispose"/>, so a test never has to unwind it by hand.
    /// </summary>
    public async Task<Document> OpenAsync(string path)
    {
        var result = await OpenWithWarningsAsync(path);
        return result.Document;
    }

    public async Task<OpenResult> OpenWithWarningsAsync(string path)
    {
        var result = await Engine.Documents.OpenAsync(
            path,
            ct: TestContext.Current.CancellationToken
        );
        _reopened.Add(result.Document);
        return result;
    }

    /// <summary>
    /// The develop SOURCE's top-left tile -- the pristine capture, read off the develop state rather
    /// than the base layer, which a commit has already overwritten.
    /// </summary>
    public byte[] SampleDevelopSource() => SampleDevelopSourceOf(Document);

    public static byte[] SampleDevelopSourceOf(Document document)
    {
        var state =
            document.CurrentRevision.Develop
            ?? throw new InvalidOperationException("The document carries no develop state.");
        var source =
            state.Source as EmbeddedSource
            ?? throw new InvalidOperationException("The develop source is not embedded pixels.");
        using var lease = source.Pixels.ReadTile(new TileIndex(0, 0));
        return lease.Pixels.ToArray();
    }

    /// <summary>The base layer's top-left tile of any document, for comparing against the capture.</summary>
    public static byte[] SampleBaseTileOf(Document document) =>
        SampleBaseTileOf(document, new TileIndex(0, 0));

    public static byte[] SampleBaseTileOf(Document document, TileIndex tile)
    {
        var layer = (RasterLayer)document.CurrentRevision.Root.Children[0];
        using var lease = layer.Surface.ReadTile(tile);
        return lease.Pixels.ToArray();
    }

    /// <summary>manifest.json exactly as the container carries it.</summary>
    public static async Task<string> ReadRawManifestAsync(string path)
    {
        await using var file = File.OpenRead(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        var entry =
            zip.GetEntry("manifest.json")
            ?? throw new InvalidOperationException($"'{path}' has no manifest.");
        await using var stream = entry.Open();
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The manifest's develop section as raw JSON, or null when the file carries none.</summary>
    public static async Task<string?> ReadManifestDevelopAsync(string path)
    {
        using var doc = JsonDocument.Parse(await ReadRawManifestAsync(path));
        return
            doc.RootElement.TryGetProperty("develop", out var develop)
            && develop.ValueKind != JsonValueKind.Null
            ? develop.GetRawText()
            : null;
    }

    /// <summary>
    /// Rewrites manifest.json in place, rebuilding the container around it. Every other entry is copied
    /// verbatim and in order, so the reader still sees a well-formed .dfp.
    /// </summary>
    public static async Task RewriteManifestAsync(string path, Func<string, string> transform)
    {
        var entries = new List<(string Name, byte[] Bytes)>();
        await using (var file = File.OpenRead(path))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            foreach (var entry in zip.Entries)
            {
                await using var stream = entry.Open();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, TestContext.Current.CancellationToken);
                entries.Add((entry.FullName, buffer.ToArray()));
            }

        using var rebuilt = new MemoryStream();
        using (var zip = new ZipArchive(rebuilt, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries)
            {
                byte[] content = string.Equals(name, "manifest.json", StringComparison.Ordinal)
                    ? Encoding.UTF8.GetBytes(transform(Encoding.UTF8.GetString(bytes)))
                    : bytes;
                await using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression)
                    .Open();
                await stream.WriteAsync(content, TestContext.Current.CancellationToken);
            }
        File.WriteAllBytes(path, rebuilt.ToArray());
    }

    /// <summary>
    /// Replaces (or, with null, removes) the manifest's whole develop section, so a test can hand the
    /// reader a section this build did not write -- a raw source, a future schema, a missing member.
    /// </summary>
    public static Task SetManifestDevelopAsync(string path, string? developJson) =>
        RewriteManifestAsync(
            path,
            manifest =>
            {
                using var doc = JsonDocument.Parse(manifest);
                using var buffer = new MemoryStream();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    bool replaced = false;
                    foreach (var member in doc.RootElement.EnumerateObject())
                    {
                        if (!member.NameEquals("develop"))
                        {
                            member.WriteTo(writer);
                            continue;
                        }
                        replaced = true;
                        WriteRaw(writer, "develop", developJson);
                    }
                    if (!replaced)
                        WriteRaw(writer, "develop", developJson);
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        );

    private static void WriteRaw(Utf8JsonWriter writer, string name, string? json)
    {
        if (json is null)
            return;
        writer.WritePropertyName(name);
        using var value = JsonDocument.Parse(json);
        value.RootElement.WriteTo(writer);
    }

    /// <summary>
    /// Rewrites the surface-table row the develop section points at, so a test can describe that one
    /// surface as a shape or depth its stored tiles do not match. Null leaves that field alone.
    /// </summary>
    public static Task SetDevelopSurfaceAsync(string path, string? formatToken, int? size) =>
        RewriteManifestAsync(
            path,
            manifest =>
            {
                using var doc = JsonDocument.Parse(manifest);
                int developSurfaceId = doc
                    .RootElement.GetProperty("develop")
                    .GetProperty("source")
                    .GetProperty("embeddedSurfaceId")
                    .GetInt32();
                using var buffer = new MemoryStream();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    foreach (var member in doc.RootElement.EnumerateObject())
                    {
                        if (!member.NameEquals("surfaces"))
                        {
                            member.WriteTo(writer);
                            continue;
                        }
                        writer.WritePropertyName("surfaces");
                        writer.WriteStartArray();
                        foreach (var row in member.Value.EnumerateArray())
                        {
                            if (row.GetProperty("surfaceId").GetInt32() != developSurfaceId)
                            {
                                row.WriteTo(writer);
                                continue;
                            }
                            writer.WriteStartObject();
                            foreach (var field in row.EnumerateObject())
                            {
                                if (formatToken is not null && field.NameEquals("format"))
                                    writer.WriteString("format", formatToken);
                                else if (
                                    size is { } px
                                    && (field.NameEquals("width") || field.NameEquals("height"))
                                )
                                    writer.WriteNumber(field.Name, px);
                                else
                                    field.WriteTo(writer);
                            }
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        );

    /// <summary>
    /// Adds a member a v0.18 reader knows nothing about to the develop section's PARAMETERS object --
    /// the shape a later version's additive parameter group arrives in (doc 10 tolerance rules).
    /// </summary>
    public static Task InjectUnknownDevelopFieldAsync(
        string path,
        string name,
        string rawJsonValue
    ) =>
        RewriteManifestAsync(
            path,
            manifest =>
            {
                using var doc = JsonDocument.Parse(manifest);
                using var buffer = new MemoryStream();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    foreach (var member in doc.RootElement.EnumerateObject())
                    {
                        if (!member.NameEquals("develop"))
                        {
                            member.WriteTo(writer);
                            continue;
                        }
                        writer.WritePropertyName("develop");
                        writer.WriteStartObject();
                        foreach (var field in member.Value.EnumerateObject())
                        {
                            if (!field.NameEquals("parameters"))
                            {
                                field.WriteTo(writer);
                                continue;
                            }
                            writer.WritePropertyName("parameters");
                            writer.WriteStartObject();
                            foreach (var group in field.Value.EnumerateObject())
                                group.WriteTo(writer);
                            writer.WritePropertyName(name);
                            using (var value = JsonDocument.Parse(rawJsonValue))
                                value.RootElement.WriteTo(writer);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndObject();
                }
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        );

    /// <summary>
    /// Every layer whose NODE the command replaced, measured against the revision the harness document
    /// opened with. Node identity is the strict form of the question: the tree is immutable, so a layer
    /// whose pixels, opacity, mask or anything else moved is necessarily a different object, and one
    /// that was carried across by the copy-on-write is necessarily the same one. The root itself is
    /// excluded -- rebuilding the spine down to the changed layer is how the sharing is expressed.
    /// </summary>
    public LayerId[] TouchedLayers(CommandResult result)
    {
        Assert.True(result.Succeeded, result.Failure?.Message ?? "the command reported failure");
        var before = new Dictionary<LayerId, LayerNode>();
        foreach (var child in _revision.Root.Children)
            CollectNodes(child, before);
        var touched = new List<LayerId>();
        foreach (var child in Document.CurrentRevision.Root.Children)
            CollectTouched(child, before, touched);
        return touched.ToArray();
    }

    private static void CollectNodes(LayerNode node, Dictionary<LayerId, LayerNode> into)
    {
        into[node.Id] = node;
        if (node is GroupLayer g)
            foreach (var child in g.Children)
                CollectNodes(child, into);
    }

    private static void CollectTouched(
        LayerNode node,
        Dictionary<LayerId, LayerNode> before,
        List<LayerId> touched
    )
    {
        if (!before.TryGetValue(node.Id, out var was) || !ReferenceEquals(was, node))
            touched.Add(node.Id);
        if (node is GroupLayer g)
            foreach (var child in g.Children)
                CollectTouched(child, before, touched);
    }

    private TileSurface Source =>
        _source ?? throw new InvalidOperationException("Harness has no source surface.");

    /// <summary>
    /// The provider under test, over this harness's own source. Held rather than rebuilt per call so
    /// its plan cache and its source pyramid survive across frames, which is what the cache guards
    /// assert on.
    /// </summary>
    public DevelopCompositeProvider Provider =>
        _provider ??= new DevelopCompositeProvider(Source, _store, Matrix3.SRgbToXyz);

    /// <summary>Forwards the provider's own source pyramid build counter (Ruling 11).</summary>
    public int SourcePyramidBuildCount => Provider.SourceBuildCount;

    /// <summary>
    /// A provider over this harness's source carrying a camera body, which the memoised
    /// <see cref="Provider"/> has none of. Deliberately NOT memoised: a caller comparing two colour
    /// paths needs providers whose profile memo has not been warmed by the other's frames.
    /// </summary>
    public DevelopCompositeProvider ProviderWithCamera(RawCameraColor? camera) =>
        new(Source, _store, Matrix3.SRgbToXyz, camera);

    /// <summary>
    /// A revision carrying develop state over this harness's source. Every other node is shared with
    /// the harness revision by reference, so two of these differ by their parameters and nothing else.
    /// </summary>
    public DocumentRevision RevisionWithDevelop(DevelopParameters parameters) =>
        RevisionWithDevelop(parameters, profiles: null);

    /// <summary>As <see cref="RevisionWithDevelop(DevelopParameters)"/>, carrying the resolver a
    /// provider asks when the parameters name a camera profile.</summary>
    public DocumentRevision RevisionWithDevelop(
        DevelopParameters parameters,
        ICameraProfileResolver? profiles
    ) =>
        _revision.WithDevelop(
            new DevelopState(
                new EmbeddedSource(Source),
                parameters,
                BaseLayerId,
                DevelopState.CurrentSchemaVersion
            )
            {
                CameraProfiles = profiles,
            }
        );

    /// <summary>Tile bytes the pool currently holds — zero once every reference to them is dropped.</summary>
    public long ResidentBytes => _store.Pool.ResidentBytes;

    /// <summary>
    /// The shape a develop commit leaves behind: a revision carrying develop state over this harness's
    /// source while its own layer tree holds nothing, so the source is pinned by the develop state
    /// alone. Paired with <see cref="ReleaseBaseRevision"/>, which drops the only other holder.
    /// </summary>
    public DocumentRevision RevisionWithDevelopButNoSourceLayer(DevelopParameters parameters)
    {
        var empty = DocumentRevision.CreateInitial(
            new RevisionId(1),
            _revision.CanvasSize,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(_revision.CanvasSize)
        );
        var withDevelop = empty.WithDevelop(
            new DevelopState(
                new EmbeddedSource(Source),
                parameters,
                BaseLayerId,
                DevelopState.CurrentSchemaVersion
            )
        );
        empty.Release();
        return withDevelop;
    }

    public void ReleaseBaseRevision() => _revision.Release();

    /// <summary>
    /// Closes the harness document exactly once, whether called here or from <see cref="Dispose"/>.
    /// Closing is what frees a document's compositor and its develop provider.
    /// </summary>
    public Task CloseDocumentAsync()
    {
        if (_document is null || _documentClosed)
            return Task.CompletedTask;
        _documentClosed = true;
        return _document.CloseAsync();
    }

    /// <summary>
    /// Publishes a revision whose develop state points at a NEW surface of the given colour, standing
    /// in for a re-develop whose source is not the one the first entry captured.
    /// </summary>
    public TileSurface PublishDevelopSource(byte b, byte g, byte r)
    {
        var current = Document.CurrentRevision;
        var replacement = TileSurface.CreateUniform(
            current.CanvasSize,
            TileFormat.Bgra8,
            Bgra(b, g, r),
            _store
        );
        var next = current.WithDevelop(
            current.Develop! with
            {
                Source = new EmbeddedSource(replacement),
            }
        );
        Document.Revisions.PublishVolatile(next);
        next.Release(); // PublishVolatile took the chain's own reference
        return replacement;
    }

    /// <summary>
    /// The reference answer for a level-0 develop tile: the source's own pixels through a plan compiled
    /// straight from <paramref name="parameters"/>, with no pyramid and no provider in the path.
    /// </summary>
    public byte[] RenderSourceTileThroughPlan(DevelopParameters parameters, TileIndex tile)
    {
        var plan = CompiledDevelopPlan.Compile(
            parameters,
            _revision.Format.Depth,
            Matrix3.SRgbToXyz
        );
        using var lease = Source.ReadTile(tile);
        var dst = new byte[_revision.Format.BytesPerTile];
        int stride = TileFormat.TileSize * _revision.Format.BytesPerPixel;
        for (int y = 0; y < TileFormat.TileSize; y++)
            plan.ProcessRow(lease.Pixels.Slice(y * stride, stride), dst.AsSpan(y * stride, stride));
        return dst;
    }

    public static DevelopTestHarness WithProvider(
        ICompositeProvider provider,
        int width,
        int height
    )
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var revision = CreateRevision(store, width, height, patch: false);
        return new DevelopTestHarness(store, revision, new Compositor(provider, store));
    }

    public static DevelopTestHarness WithLayerTree(int width, int height)
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        // A patch layer keeps the level-0 tiles unequal, so a derived level is genuinely a blend of
        // four different children rather than a value any implementation would land on by accident.
        var revision = CreateRevision(store, width, height, patch: true);
        return new DevelopTestHarness(
            store,
            revision,
            new Compositor(new LayerTreeCompositeProvider(), store)
        );
    }

    public static DevelopTestHarness WithSolidSource(int width, int height, byte b, byte g, byte r)
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var source = TileSurface.CreateUniform(
            new SizeI(width, height),
            TileFormat.Bgra8,
            Bgra(b, g, r),
            store
        );
        return FromSource(store, width, height, source);
    }

    /// <summary>
    /// A per-pixel checkerboard of black and white: every 2x2 block averages to exactly 128, which
    /// makes a downsampled level a meaningful check of the box average rather than a value any
    /// implementation -- even a wrong one -- would land on by accident, the way a uniform source would.
    /// </summary>
    public static DevelopTestHarness WithCheckerSource(int width, int height) =>
        WithCheckerSource(width, height, 0x00, 0xFF);

    /// <summary>
    /// The same checker between two chosen greys. Mid-tone values make a level-0-versus-level-k
    /// difference visible AND keep both greys inside the range a tone curve actually moves, which
    /// black and white -- the curve's fixed points -- do not.
    /// </summary>
    public static DevelopTestHarness WithCheckerSource(int width, int height, byte low, byte high)
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var size = new SizeI(width, height);
        var blank = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(blank, store);
        for (int ty = 0; ty < blank.TilesY; ty++)
        for (int tx = 0; tx < blank.TilesX; tx++)
            FillChecker(writer.GetTileSpan(new TileIndex(tx, ty)), low, high);
        var source = writer.Complete(out var delta);
        var harness = FromSource(store, width, height, source);
        // FromSource's DocumentRevision already AddRef'd `source` via AddRefSurfaces, so hand off the
        // writer's transient rent-ref (ReleaseAfters) and drop the (uniform, refcount-free) pre-images
        // -- same ownership handoff PsdLayerImporter's SurfaceCollector.Build uses for a fixture with
        // no undo history to keep.
        delta.ReleaseAfters();
        delta.Dispose();
        return harness;
    }

    /// <summary>
    /// A Bgra8 (or, with <paramref name="sixteenBit"/>, Bgra16) source painted pixel by pixel through
    /// <paramref name="paint"/> (default <see cref="Texture"/>). Pixels past the canvas, inside the edge
    /// tiles, stay transparent black.
    /// </summary>
    public static DevelopTestHarness WithPaintedSource(
        int width,
        int height,
        Func<int, int, (byte B, byte G, byte R)>? paint = null,
        bool sixteenBit = false,
        Func<int, int, byte>? alpha = null
    )
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var blank = TileSurface.CreateUniform(
            new SizeI(width, height),
            sixteenBit ? TileFormat.Bgra16 : TileFormat.Bgra8,
            0ul,
            store
        );
        using var writer = new SurfaceWriter(blank, store);
        PaintTiles(writer, blank, width, height, paint ?? Texture, alpha);
        var source = writer.Complete(out var delta);
        var harness = FromSource(store, width, height, source);
        // The same ownership handoff WithCheckerSource makes.
        delta.ReleaseAfters();
        delta.Dispose();
        return harness;
    }

    internal static void PaintTiles(
        SurfaceWriter writer,
        TileSurface surface,
        int width,
        int height,
        Func<int, int, (byte B, byte G, byte R)> paint,
        Func<int, int, byte>? alpha = null
    )
    {
        const int S = TileFormat.TileSize;
        bool sixteen = surface.Format.Depth == PixelDepth.Unorm16;
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            var tile = writer.GetTileSpan(new TileIndex(tx, ty));
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                int px = tx * S + x,
                    py = ty * S + y;
                if (px >= width || py >= height)
                    continue;
                var (b, g, r) = paint(px, py);
                if (sixteen)
                {
                    var px16 = tile.Slice((y * S + x) * 8, 8);
                    BinaryPrimitives.WriteUInt16LittleEndian(px16, (ushort)(b * 257));
                    BinaryPrimitives.WriteUInt16LittleEndian(px16[2..], (ushort)(g * 257));
                    BinaryPrimitives.WriteUInt16LittleEndian(px16[4..], (ushort)(r * 257));
                    BinaryPrimitives.WriteUInt16LittleEndian(px16[6..], 0xFFFF);
                    continue;
                }
                int o = (y * S + x) * 4;
                tile[o] = b;
                tile[o + 1] = g;
                tile[o + 2] = r;
                tile[o + 3] = alpha?.Invoke(px, py) ?? 0xFF;
            }
        }
    }

    /// <summary>A deterministic photograph stand-in: a sawtooth gradient, a hard-edged block pattern
    /// and hashed noise, a little different per channel.</summary>
    public static (byte B, byte G, byte R) Texture(int x, int y)
    {
        uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663);
        hash ^= hash >> 13;
        hash *= 0x5bd1e995;
        hash ^= hash >> 15;
        int noise = (int)(hash % 41) - 20;
        int block = ((x / 37) + (y / 29)) % 2 == 0 ? 0 : 60;
        int value = 40 + (x * 3 + y * 2) % 120 + block;
        return (
            Clamp(value * 4 / 5 + noise),
            Clamp(value + noise / 2),
            Clamp(value * 11 / 10 - noise)
        );

        static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
    }

    /// <summary>
    /// Wraps a raw source surface as a one-layer document: <see cref="CreateSourcePyramid"/> reads
    /// <paramref name="source"/> directly, while <see cref="PublishParameterChange"/> needs the
    /// compositor this also builds.
    /// </summary>
    private static DevelopTestHarness FromSource(
        TileStore store,
        int width,
        int height,
        TileSurface source
    )
    {
        var size = new SizeI(width, height);
        var root = GroupLayer
            .NewRoot(size)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, "Source", source, new PointI(0, 0)))
            );
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        return new DevelopTestHarness(
            store,
            revision,
            new Compositor(new LayerTreeCompositeProvider(), store),
            source
        );
    }

    /// <summary>A real <see cref="Document"/> whose only layer is a raster base -- what Develop expects.</summary>
    public static DevelopTestHarness SingleLayerDocument(int width, int height) =>
        DocumentWith(width, height, textAtTheBottom: false);

    public static DevelopTestHarness SingleLayerDocumentWithoutRawDecoder(int width, int height) =>
        DocumentWith(width, height, textAtTheBottom: false, withRawDecoder: false);

    /// <summary>
    /// A raster base with a second raster layer stacked on top of it: the shape a develop commit warns
    /// about, and the one that makes "touches only the base layer" a question with a wrong answer.
    /// </summary>
    public static DevelopTestHarness DocumentWithLayerAbove(int width, int height) =>
        DocumentWith(width, height, textAtTheBottom: false, layerAbove: true);

    /// <summary>
    /// A document whose BOTTOM layer is text rather than raster, so Develop has no pristine pixels to
    /// capture and must refuse (spec section 3.7). A raster layer sits above it, so the refusal cannot
    /// be an artefact of the document having no pixels at all.
    /// </summary>
    public static DevelopTestHarness DocumentWithTextLayerAtTheBottom(int width, int height) =>
        DocumentWith(width, height, textAtTheBottom: true);

    /// <summary>
    /// A real document whose one raster layer is painted by <see cref="Texture"/>, on an engine with
    /// <paramref name="workerThreads"/> workers. One worker is the configuration a bake that fanned out
    /// onto the engine's own pool would deadlock in.
    /// </summary>
    public static DevelopTestHarness TexturedDocument(int width, int height, int workerThreads = 2)
    {
        var engine = EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = workerThreads,
                Gpu = GpuMode.Off,
                RawDecoder = new Formats.FixtureRawDecoder(),
            }
        );
        var size = new SizeI(width, height);
        var blank = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, engine.Store);
        using var writer = new SurfaceWriter(blank, engine.Store);
        PaintTiles(writer, blank, width, height, Texture);
        var surface = writer.Complete(out var delta);
        var root = GroupLayer
            .NewRoot(size)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(Raster(1, "Background", surface, new PointI(0, 0)))
            );
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        // The same ownership handoff WithCheckerSource makes.
        delta.ReleaseAfters();
        delta.Dispose();
        return new DevelopTestHarness(
            engine.Store,
            revision,
            new Compositor(new LayerTreeCompositeProvider(), engine.Store),
            surface,
            new Document(engine, DocumentId.New(), revision),
            engine
        );
    }

    private static DevelopTestHarness DocumentWith(
        int width,
        int height,
        bool textAtTheBottom,
        bool layerAbove = false,
        bool withRawDecoder = true
    )
    {
        var engine = EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                RawDecoder = withRawDecoder ? new Formats.FixtureRawDecoder() : null,
            }
        );
        var size = new SizeI(width, height);
        var children = ImmutableArray.CreateBuilder<LayerNode>();
        if (textAtTheBottom)
            children.Add(new TextLayer(Common(1, "Caption"), TextContent.Empty));
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, Opaque(0x40), engine.Store);
        children.Add(Raster((uint)children.Count + 1, "Background", surface, new PointI(0, 0)));
        if (layerAbove)
            children.Add(Patch(engine.Store, (uint)children.Count + 1, 0xC0, new PointI(0, 0)));
        var root = GroupLayer.NewRoot(size).WithChildren(children.ToImmutable());
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        return new DevelopTestHarness(
            engine.Store,
            revision,
            new Compositor(new LayerTreeCompositeProvider(), engine.Store),
            textAtTheBottom ? null : surface,
            new Document(engine, DocumentId.New(), revision),
            engine
        );
    }

    public DevelopSourcePyramid CreateSourcePyramid() =>
        new(
            _source ?? throw new InvalidOperationException("Harness has no source surface."),
            _store
        );

    /// <summary>
    /// One frame of a slider drag: a revision carrying the new parameters, rendered through the real
    /// develop provider. This is what a publish does -- the parameters ride on the revision and the
    /// provider reads them off the revision it is handed -- so anything a parameter change can reach,
    /// this call reaches too.
    /// </summary>
    public void PublishParameterChange(DevelopParameters parameters)
    {
        var revision = RevisionWithDevelop(parameters);
        var dst = new byte[_revision.Format.BytesPerTile];
        Provider.RenderBaseTile(revision, new TileIndex(0, 0), dst);
    }

    /// <summary>
    /// A document's OWN compositor rendering its top-left tile at the revision it is currently on --
    /// the preview a person is looking at mid-gesture, taken through the provider Develop installed
    /// rather than through a plan a test compiled for itself.
    /// </summary>
    public static byte[] PreviewTileOf(Document document) =>
        PreviewTileOf(document, new TileIndex(0, 0));

    public static byte[] PreviewTileOf(Document document, TileIndex tile)
    {
        var revision = document.CurrentRevision;
        using var lease = document.Compositor.CompositeTile(
            revision,
            document.Compositor.TakeStamp(),
            0,
            tile,
            TestContext.Current.CancellationToken
        );
        return lease.Pixels.ToArray();
    }

    public CompositeResult CompositeTile(int level, TileIndex tile)
    {
        using var lease = _compositor.CompositeTile(
            _revision,
            _compositor.TakeStamp(),
            level,
            tile,
            TestContext.Current.CancellationToken
        );
        return new CompositeResult(lease.Pixels.ToArray());
    }

    /// <summary>
    /// Builds the reference composite for a pyramid level the way the compositor did before the
    /// level hook existed: recursively downsampling four children down to level-0 composites.
    /// </summary>
    public byte[] DeriveFromLevelZero(int level, TileIndex tile)
    {
        if (level == 0)
            return CompositeTile(0, tile).Span.ToArray();

        var dst = new byte[_revision.Format.BytesPerTile];
        for (int q = 0; q < 4; q++)
        {
            var child = DeriveFromLevelZero(
                level - 1,
                new TileIndex(tile.X * 2 + (q & 1), tile.Y * 2 + (q >> 1))
            );
            PyramidMath.Downsample2x2(child, dst, q & 1, q >> 1, _revision.Format);
        }
        return dst;
    }

    public void Dispose()
    {
        // Closing the document is what exercises its own teardown -- compositor, develop provider,
        // history anchors -- so the harness must not skip it.
        CloseDocumentAsync().GetAwaiter().GetResult();
        foreach (var document in _reopened)
            document.CloseAsync().GetAwaiter().GetResult();
        _reopened.Clear();
        _provider?.Dispose();
        _compositor.Dispose();
        foreach (string path in _tempFiles)
            File.Delete(path);
        _tempFiles.Clear();
    }

    private static DocumentRevision CreateRevision(
        TileStore store,
        int width,
        int height,
        bool patch
    )
    {
        var size = new SizeI(width, height);
        var children = ImmutableArray.CreateBuilder<LayerNode>();
        children.Add(
            Raster(
                1,
                "Background",
                TileSurface.CreateUniform(size, TileFormat.Bgra8, Opaque(0x30), store),
                new PointI(0, 0)
            )
        );
        if (patch)
        {
            // Two patches on different quadrants: with a uniform or diagonally symmetric image a
            // wrong derivation would still land on the right bytes, so the guard could not fail.
            children.Add(Patch(store, 2, 0xC0, new PointI(0, 0)));
            children.Add(Patch(store, 3, 0x80, new PointI(TileFormat.TileSize, 0)));
        }
        var root = GroupLayer.NewRoot(size).WithChildren(children.ToImmutable());
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
    }

    private static RasterLayer Patch(TileStore store, uint id, byte value, PointI origin) =>
        Raster(
            id,
            $"Patch{id}",
            TileSurface.CreateUniform(
                new SizeI(TileFormat.TileSize, TileFormat.TileSize),
                TileFormat.Bgra8,
                Opaque(value),
                store
            ),
            origin
        );

    private static ulong Opaque(byte v) => (ulong)(v | (uint)v << 8 | (uint)v << 16 | 0xFF000000u);

    private static ulong Bgra(byte b, byte g, byte r) =>
        (ulong)(b | (uint)g << 8 | (uint)r << 16 | 0xFF000000u);

    private static void FillChecker(Span<byte> tile, byte low, byte high)
    {
        const int S = TileFormat.TileSize;
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            byte v = ((x + y) & 1) == 0 ? low : high;
            int o = (y * S + x) * 4;
            tile[o] = v;
            tile[o + 1] = v;
            tile[o + 2] = v;
            tile[o + 3] = 0xFF;
        }
    }

    private static LayerCommon Common(uint id, string name) =>
        new(
            new LayerId(id),
            name,
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            null,
            LayerEffectStack.Empty,
            (ulong)id
        );

    private static RasterLayer Raster(uint id, string name, TileSurface surface, PointI origin) =>
        new(Common(id, name), surface, origin);

    internal sealed class CompositeResult(byte[] pixels)
    {
        public ReadOnlySpan<byte> Span => pixels;
    }
}
