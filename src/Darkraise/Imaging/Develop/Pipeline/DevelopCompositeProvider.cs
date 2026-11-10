using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Composites a document from its develop pipeline instead of its layer tree (spec §3.4). Level tiles
/// are answered directly off the source pyramid, so a slider frame costs the level's pixels rather
/// than the document's.
/// </summary>
public sealed class DevelopCompositeProvider : ICompositeProvider, IDisposable
{
    private readonly DevelopSourcePyramid _pyramid;
    private readonly TileSurface _source;
    private readonly Matrix3 _documentRgbToXyz;
    private readonly PlanePool _pool;

    /// <summary>The camera colour of the raw file these pixels were decoded from, or null for a
    /// rendered source. Fixed for the life of the provider, because a provider is keyed on the surface
    /// it was built over and that surface came from exactly one origin -- which is why it is held here
    /// rather than keyed into <see cref="PlanFor"/> alongside the parameters.</summary>
    private readonly RawCameraColor? _camera;
    private readonly Lock _gate = new();

    // The two most recent plans, as CoarseFor keeps two coarse results: while a superseded frame's last
    // tiles finish beside the newer frame's, the two parameter sets alternate, and one entry would
    // recompile on every tile.
    private CompiledDevelopPlan? _cached;
    private CompiledDevelopPlan? _cachedOlder;
    private int _compileCount;

    // The two most recent coarse results, so a render pinned to the previous revision does not evict
    // the current one (spec §3.3). Guarded by their own lock: a build holds it for its whole run.
    private readonly Lock _coarseGate = new();
    private (CoarseKey Key, CoarseResult Result)? _coarseNewest;
    private (CoarseKey Key, CoarseResult Result)? _coarseOlder;
    private int _coarseBuildCount;

    // The coarse request in flight for each key and the renders registered against it.
    // A drag of a slider the key does not read cancels every frame's render while the key stays put, so
    // the build runs on the request's own token, and that is cancelled only once no registered render is
    // still live. Guarded by its own lock, never taken while waiting for _coarseGate's.
    private readonly Lock _coarseRegistry = new();
    private readonly Dictionary<CoarseKey, CoarseRequest> _coarseRequests = [];

    // The identity the memoised source below was resolved for, and "" for no profile. Null means
    // nothing has been resolved yet, which is why this is not simply compared against the id: "" is a
    // legitimate answer that must not be re-resolved on every compile.
    private string? _colorSourceIdentity;
    private CameraColorSource? _colorSource;

    internal DevelopCompositeProvider(
        TileSurface source,
        TileStore store,
        Matrix3 documentRgbToXyz,
        RawCameraColor? camera = null,
        PlanePool? pool = null
    )
    {
        _pyramid = new DevelopSourcePyramid(source, store);
        _source = source;
        _documentRgbToXyz = documentRgbToXyz;
        _camera = camera;
        _pool = pool ?? PlanePool.Shared;
    }

    internal int CompileCount
    {
        get
        {
            lock (_gate)
                return _compileCount;
        }
    }

    internal int CoarseBuildCount
    {
        get
        {
            lock (_coarseGate)
                return _coarseBuildCount;
        }
    }

    internal Action? CoarseBuildStartedForTests { get; set; }

    internal Action? CoarseBuildFinishedForTests { get; set; }

    internal int CoarseLiveForTests
    {
        get
        {
            lock (_coarseRegistry)
                return _coarseRequests.Values.Sum(r => r.Live);
        }
    }

    internal int SourceBuildCount => _pyramid.BuildCount;

    /// <summary>The pristine surface this provider's pyramid was built over. Its identity is what a
    /// caller keys the provider on: a provider over other pixels composites another image.</summary>
    internal TileSurface Source => _source;

    public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default) =>
        RenderAtLevel(revision, 0, tile, dst, ct);

    public bool TryRenderLevelTile(
        DocumentRevision revision,
        int level,
        TileIndex tile,
        Span<byte> dst,
        CancellationToken ct = default
    ) => RenderAtLevel(revision, level, tile, dst, ct);

    private bool RenderAtLevel(DocumentRevision revision, int level, TileIndex tile, Span<byte> dst, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Parameters come from the revision we were handed, never from session state: a render pinned
        // to an older revision must paint that revision (spec §3.6). Nothing on this type may hold the
        // parameters of the last frame, or a fast drag would tear one.
        if (revision.Develop is not { } state)
            return false;

        var plan = PlanFor(state, revision.Format.Depth);
        if (!state.Geometry.IsIdentity)
        {
            const int S = TileFormat.TileSize;
            DevelopRegionRenderer.Render(
                plan,
                _pyramid,
                plan.Spatial.HasCoarse ? CoarseFor(plan, ct) : null,
                state.Geometry,
                state.PreviewFrame ?? new RectD(0, 0, revision.CanvasSize.Width, revision.CanvasSize.Height),
                level,
                new RectI(tile.X * S, tile.Y * S, S, S),
                dst,
                S * revision.Format.BytesPerPixel,
                _pool,
                ct
            );
            return true;
        }
        var placement = new VignettePlacement(
            level,
            Matrix3x2D.Identity,
            state.PreviewFrame ?? new RectD(0, 0, revision.CanvasSize.Width, revision.CanvasSize.Height)
        );
        if (plan.HasSpatial)
        {
            SpatialTileRenderer.RenderTile(
                plan,
                _pyramid,
                plan.Spatial.HasCoarse ? CoarseFor(plan, ct) : null,
                level,
                tile,
                dst,
                _pool,
                ct,
                placement: placement
            );
            return true;
        }
        using var lease = _pyramid.GetTile(level, tile, ct);
        int stride = TileFormat.TileSize * revision.Format.BytesPerPixel;
        for (int y = 0; y < TileFormat.TileSize; y++)
            plan.ProcessRow(
                lease.Pixels.Slice(y * stride, stride),
                dst.Slice(y * stride, stride),
                placement,
                tile.X * TileFormat.TileSize,
                tile.Y * TileFormat.TileSize + y
            );
        return true;
    }

    /// <summary>
    /// The plan for this state. The cache needs NO profile key of its own: the chosen profile's
    /// identity lives in <see cref="DevelopParameters"/>, which is what the key already compares, so
    /// changing profiles changes the key by construction. Keying on the parsed profile object instead
    /// would silently never hit -- <c>DcpProfile</c> is a record over arrays, so its equality is
    /// reference equality.
    /// </summary>
    private CompiledDevelopPlan PlanFor(DevelopState state, PixelDepth depth)
    {
        // Stripped BEFORE the cache compare: the cached plan holds the stripped record, so comparing the
        // raw one would recompile on every tile of a document with a section switched off.
        var parameters = state.Parameters.WithoutDisabledSections();
        lock (_gate)
        {
            if (Matches(_cached, parameters, depth, state.Preview))
                return _cached;
            if (Matches(_cachedOlder, parameters, depth, state.Preview))
                return _cachedOlder;
            _compileCount++;
            _cachedOlder = _cached;
            _cached = CompiledDevelopPlan.Compile(
                parameters,
                depth,
                _documentRgbToXyz,
                camera: ColorSourceFor(parameters, state.CameraProfiles),
                preview: state.Preview
            );
            return _cached;
        }
    }

    // Structural equality is the cache key (doc 06 CompiledAdjustment pattern).
    private static bool Matches(
        [NotNullWhen(true)] CompiledDevelopPlan? plan,
        DevelopParameters parameters,
        PixelDepth depth,
        SharpeningPreview preview
    ) => plan is not null && plan.Depth == depth && plan.Parameters == parameters && plan.Preview == preview;

    /// <summary>
    /// The coarse result for this plan, built once per <see cref="CoarseKey"/>. Tile renders call this
    /// concurrently from RenderDirector's Parallel.For; building under the lock makes the others wait for
    /// the one build instead of each running its own. The build reads only the source pyramid, whose
    /// cache locks never call back into this one. Keyed on parameters rather than on the plan instance:
    /// every plan here comes from <see cref="PlanFor"/>, whose colour-source memo is this provider's, so
    /// two plans with one key resolve the same colour.
    /// <para>The build runs on its request's token, not the asking render's: every render that asks for a key
    /// registers against that key's request, and the request is cancelled only when every registered render
    /// has been cancelled. A cancelled build stores nothing; one that finishes after its last render was
    /// cancelled is stored anyway, because the work is done and a later frame may want it.</para>
    /// </summary>
    private CoarseResult CoarseFor(CompiledDevelopPlan plan, CancellationToken ct)
    {
        var key = CoarseKey.For(plan.Parameters, plan.Depth);
        var claim = Join(key);
        try
        {
            using (ct.Register(static c => ((CoarseClaim)c!).Release(cancelled: true), claim))
                lock (_coarseGate)
                {
                    ct.ThrowIfCancellationRequested();
                    if (_coarseNewest is { } newest && newest.Key == key)
                        return newest.Result;
                    if (_coarseOlder is { } older && older.Key == key)
                        return older.Result;
                    CoarseBuildStartedForTests?.Invoke();
                    var built = CoarsePass.Build(plan, _pyramid, _pool, claim.Request.Cts.Token);
                    CoarseBuildFinishedForTests?.Invoke();
                    _coarseBuildCount++;
                    _coarseOlder = _coarseNewest;
                    _coarseNewest = (key, built);
                    return built;
                }
        }
        finally
        {
            claim.Release(cancelled: false);
            Leave(claim.Request);
        }
    }

    private CoarseClaim Join(CoarseKey key)
    {
        lock (_coarseRegistry)
        {
            if (!_coarseRequests.TryGetValue(key, out var request))
                _coarseRequests.Add(key, request = new CoarseRequest(key));
            request.Live++;
            request.Holders++;
            return new CoarseClaim(this, request);
        }
    }

    // A render stops wanting the build: its token was cancelled, or it is done with CoarseFor. The last live
    // render out removes the request, so a later render for the key starts a fresh one; only a cancellation
    // cancels it, outside the lock, because Cancel runs the build's callbacks.
    private void ReleaseLive(CoarseRequest request, bool cancelled)
    {
        bool cancel = false;
        lock (_coarseRegistry)
        {
            if (--request.Live == 0)
            {
                if (_coarseRequests.TryGetValue(request.Key, out var current) && ReferenceEquals(current, request))
                    _coarseRequests.Remove(request.Key);
                cancel = cancelled;
            }
        }
        if (cancel)
            request.Cts.Cancel();
    }

    // Holders outlive Live: a render's token callback can still be cancelling the source after the render
    // stopped being live, and CancellationTokenRegistration.Dispose waits for that callback, so the source
    // is disposed only once every render that joined has also left.
    private void Leave(CoarseRequest request)
    {
        lock (_coarseRegistry)
        {
            if (--request.Holders > 0)
                return;
        }
        request.Cts.Dispose();
    }

    private sealed class CoarseRequest(CoarseKey key)
    {
        internal CoarseKey Key { get; } = key;
        internal CancellationTokenSource Cts { get; } = new();
        internal int Live;
        internal int Holders;
    }

    // One render's registration. Release runs at most once, from the token's callback or from CoarseFor's
    // finally, whichever comes first.
    private sealed class CoarseClaim(DevelopCompositeProvider owner, CoarseRequest request)
    {
        private int _released;

        internal CoarseRequest Request => request;

        internal void Release(bool cancelled)
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                owner.ReleaseLive(request, cancelled);
        }
    }

    /// <summary>
    /// The colour source for these parameters, resolved at most once per identity. Resolving on every
    /// compile would re-read and re-hash the profile file on each distinct slider position of a drag,
    /// which is real disk work in the middle of an interactive gesture; the identity is the only input
    /// that can change which profile is chosen, so remembering the last one answered is sufficient.
    ///
    /// <para>KNOWN GAP, deliberately left: the memo does not distinguish "this identity resolves to no
    /// profile" from "this identity failed to resolve THIS TIME". A profile file that is transiently
    /// unreadable at the first compile pins the document to <c>EmbeddedCameraColor</c> for the life of
    /// the provider, silently, until the document is reopened. Retrying on null, or memoising only
    /// successful resolutions, is the v0.23 shape; it is recorded in
    /// <c>docs/v0.22-deferred-findings.md</c> §8 rather than fixed here because reaching it needs a
    /// file that fails one read and succeeds the next.</para>
    /// </summary>
    private CameraColorSource? ColorSourceFor(DevelopParameters parameters, Formats.Dcp.ICameraProfileResolver? profiles)
    {
        string id = parameters.CameraProfileId ?? "";
        if (_colorSourceIdentity is { } previous && string.Equals(previous, id, StringComparison.Ordinal))
            return _colorSource;
        _colorSource = DevelopColorSource.For(_camera, parameters, profiles);
        _colorSourceIdentity = id;
        return _colorSource;
    }

    public void Dispose() => _pyramid.Dispose();
}
