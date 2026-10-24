using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The headless half of the Properties panel (FR-UI-06): which editor the selected layer gets, the
/// curve state behind the Curves editor, the scrub lifecycle and the histogram underlay request. The
/// rendered forms are D1.
/// </summary>
public sealed class PropertiesPanelViewModel : ObservableObject
{
    private readonly IHistogramPort _histogram;
    private readonly AdjustmentScrubBinder _binder;
    private AdjustmentKind? _kind;
    private LayerId? _layer;
    private HistogramData? _histogramData;
    private bool _histogramIsPreviewQuality;
    private AdjustmentParameters? _parameters;
    private ImmutableArray<FieldSpec> _fields = [];

    public PropertiesPanelViewModel(IAdjustmentScrubPort scrub, IHistogramPort histogram)
    {
        _histogram = histogram;
        _binder = new AdjustmentScrubBinder(scrub);
    }

    public CurvesEditorState Curves { get; } = new();

    public AdjustmentKind? Kind
    {
        get => _kind;
        private set => Set(ref _kind, value);
    }

    public LayerId? Layer
    {
        get => _layer;
        private set => Set(ref _layer, value);
    }

    public HistogramData? Histogram
    {
        get => _histogramData;
        private set => Set(ref _histogramData, value);
    }

    public bool HistogramIsPreviewQuality
    {
        get => _histogramIsPreviewQuality;
        private set => Set(ref _histogramIsPreviewQuality, value);
    }

    public bool ShowsCurveEditor => _kind == AdjustmentKind.Curves;

    public bool ShowsHistogramUnderlay => _kind is AdjustmentKind.Levels or AdjustmentKind.Curves;

    /// <summary>
    /// The record the editor is currently editing. Advanced by every scrub so a second field starts from
    /// the first field's value — without this, adjusting brightness and then contrast would send the
    /// engine a record with the original brightness, silently undoing the first drag.
    /// </summary>
    public AdjustmentParameters? Parameters
    {
        get => _parameters;
        private set => Set(ref _parameters, value);
    }

    public ImmutableArray<FieldSpec> Fields
    {
        get => _fields;
        private set => Set(ref _fields, value);
    }

    public void Select(LayerId layer, AdjustmentKind kind, AdjustmentParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        Layer = layer;
        Kind = kind;
        Parameters = parameters;
        Fields = AdjustmentFormSpec.Fields(kind);
        if (parameters is CurvesParameters curves)
            Curves.LoadFrom(curves);
        Raise(nameof(ShowsCurveEditor));
        Raise(nameof(ShowsHistogramUnderlay));
    }

    /// <summary>
    /// The selected layer's values as the document now holds them, after an undo, a redo or a commit moved them.
    /// Ignored while a drag holds the scrub, for a different layer or kind (which only a selection change brings),
    /// and for values already shown. True when the panel changed.
    /// </summary>
    public bool Resync(LayerId layer, AdjustmentKind kind, AdjustmentParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (_binder.IsActive || _layer != layer || _kind != kind || Equals(_parameters, parameters))
            return false;
        Parameters = parameters;
        if (parameters is CurvesParameters curves)
            Curves.LoadFrom(curves);
        return true;
    }

    /// <summary>Nothing editable is selected: an empty selection, several layers, or a raster layer.</summary>
    public void Clear()
    {
        Layer = null;
        Kind = null;
        Parameters = null;
        Fields = [];
        Histogram = null;
        // Otherwise a later Select of a non-Curves layer leaves the previous curve behind, and a queued
        // ScrubCurvesAsync callback (guarded by kind, not by staleness) would still read it as "no curve
        // here" only by luck — reset it explicitly rather than relying on that.
        Curves.LoadFrom(new CurvesParameters(null, null, null, null));
        Raise(nameof(ShowsCurveEditor));
        Raise(nameof(ShowsHistogramUnderlay));
    }

    /// <summary>One drag is one history entry; returns false when no adjustment layer is selected.</summary>
    public Task<bool> ScrubAsync(AdjustmentParameters value, CancellationToken ct = default) =>
        _layer is { } layer ? _binder.EditAsync(layer, value, ct) : Task.FromResult(false);

    public Task<bool> ScrubFieldAsync(SliderField field, double value, CancellationToken ct = default) =>
        ScrubToAsync(p => field.Set(p, value), ct);

    public Task<bool> ScrubCheckAsync(CheckField field, bool value, CancellationToken ct = default) =>
        ScrubToAsync(p => field.Set(p, value), ct);

    /// <summary>
    /// The curve control edits CurvesEditorState directly; this turns that state into a scrub. Refuses
    /// unless a Curves layer is actually selected — a queued curve-drag callback that fires after the
    /// selection has moved on to a different kind must not silently send a stale CurvesParameters record
    /// for a layer that isn't Curves.
    /// </summary>
    public Task<bool> ScrubCurvesAsync(CancellationToken ct = default) =>
        _kind == AdjustmentKind.Curves ? ScrubToAsync(_ => Curves.ToParameters(), ct) : Task.FromResult(false);

    private async Task<bool> ScrubToAsync(Func<AdjustmentParameters, AdjustmentParameters> change, CancellationToken ct)
    {
        if (_layer is not { } layer || _parameters is not { } current)
            return false;
        var next = change(current);
        if (!await _binder.EditAsync(layer, next, ct).ConfigureAwait(true))
            return false;
        // Only after the engine accepted it: a refused edit (another layer's scrub is live) must not
        // leave the panel showing a value the document does not have.
        Parameters = next;
        return true;
    }

    public Task ReleaseAsync(CancellationToken ct = default) => _binder.ReleaseAsync(ct);

    public Task CancelScrubAsync() => _binder.CancelAsync();

    /// <summary>
    /// Puts the selected adjustment's values back to its kind's defaults as one history entry. False when nothing is
    /// selected, the values already are the defaults, or the engine refused the edit. For Curves the curve editor is
    /// reloaded afterwards, which issues fresh point ids.
    /// </summary>
    public async Task<bool> ResetAsync(CancellationToken ct = default)
    {
        if (_kind is not { } kind || _parameters is null)
            return false;
        var defaults = AdjustmentDefaults.For(kind);
        if (IsDefault(_parameters, defaults))
            return false;
        if (!await ScrubToAsync(_ => defaults, ct).ConfigureAwait(true))
            return false;
        await ReleaseAsync(ct).ConfigureAwait(true);
        if (defaults is CurvesParameters curves)
            Curves.LoadFrom(curves);
        return true;
    }

    // An imported layer can spell the identity curve out as points where the defaults leave a channel null, and a
    // CurveDefinition's points compare by reference, so Equals alone would call it a change.
    private static bool IsDefault(AdjustmentParameters parameters, AdjustmentParameters defaults) =>
        parameters is CurvesParameters curves
            ? IsIdentity(curves.Composite) && IsIdentity(curves.Red) && IsIdentity(curves.Green) && IsIdentity(curves.Blue)
            : Equals(parameters, defaults);

    // The engine draws a natural spline through the points and holds the ends flat, so points from (0, 0) to (1, 1)
    // all on the diagonal draw the diagonal itself.
    private static bool IsIdentity(CurveDefinition? curve) =>
        curve is null
        || (
            !curve.Points.IsDefault
            && curve.Points.Length >= 2
            && curve.Points[0] == new PointD(0, 0)
            && curve.Points[^1] == new PointD(1, 1)
            && curve.Points.All(p => p.X == p.Y)
        );

    public async Task RefreshHistogramAsync(CancellationToken ct = default)
    {
        if (_layer is not { } layer)
            return;
        // AdjustmentInput is the scope that shows what the adjustment is about to act on (doc 06);
        // Composite would draw the result, not the input.
        var data = await _histogram
            .ComputeAsync(
                new HistogramRequest(HistogramScope.AdjustmentInput, layer, RespectSelection: false, ExactFullRes: false),
                ct
            )
            .ConfigureAwait(true);
        Histogram = data;
        HistogramIsPreviewQuality = data.IsPreviewQuality;
    }
}
