using System.ComponentModel;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// What the Properties footer acts through (spec §6.4): the layer commands (clip to the layer below, delete), the
/// document's layer rows (the shown layer's visibility and clip state) and the visibility toggle.
/// </summary>
public sealed record PropertiesFooter(LayerActions Actions, ILayerTreeSource Layers, Func<LayerId, Task> ToggleVisibility);

/// <summary>
/// Projects <see cref="PropertiesPanelViewModel"/> onto the Properties panel (FR-UI-06): whichever
/// controls the selected adjustment's <see cref="PropertiesPanelViewModel.Fields"/> ask for, and the
/// scrub gesture that turns a slider, checkbox or curve-plot edit into an engine session. The
/// histogram underlay (task 11) paints behind the Curves plot (inside <see cref="CurveEditorControl"/>
/// itself) and behind the Levels sliders (this view's own <see cref="HistogramBackdropStack"/>).
/// </summary>
public static class PropertiesPanelView
{
    private const string StatusLabelName = "status";
    private const string FooterName = "PropertiesFooter";
    private const string CurveChannelsName = "CurveChannel";
    private const string PointInputName = "Input";
    private const string PointOutputName = "Output";

    /// <summary>
    /// Builds the panel, adds it to <paramref name="host"/>, and keeps it in sync with
    /// <paramref name="model"/> until the returned handle is disposed. Without <paramref name="footer"/> the footer's
    /// layer buttons are built disabled.
    /// </summary>
    public static IDisposable Attach(Panel host, PropertiesPanelViewModel model, PropertiesFooter? footer = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        return new Attachment(host, model, footer);
    }

    /// <summary>
    /// Test seam mirroring <see cref="ColorPanelView"/>'s private tree walk, generalized to return every
    /// match rather than one by name: an adjustment form nests each control inside a label/control
    /// <see cref="StackPanel"/>, so a flat <c>host.Children</c> index cannot reach a slider directly.
    /// </summary>
    internal static IEnumerable<PanelSlider> SlidersForTest(Panel host) => Descendants<PanelSlider>(host);

    internal static IEnumerable<Label> LabelsForTest(Panel host) => Descendants<Label>(host);

    internal static IEnumerable<CheckBox> CheckBoxesForTest(Panel host) => Descendants<CheckBox>(host);

    internal static IEnumerable<CurveEditorControl> CurveEditorsForTest(Panel host) => Descendants<CurveEditorControl>(host);

    internal static (SegmentedControl Channels, ScrubField Input, ScrubField Output) CurveControlsForTest(Panel host) =>
        (
            Descendants<SegmentedControl>(host).Single(c => c.Name == CurveChannelsName),
            Descendants<ScrubField>(host).Single(f => f.Name == PointInputName),
            Descendants<ScrubField>(host).Single(f => f.Name == PointOutputName)
        );

    internal static void BeginPointScrubForTest(IDisposable attachment) =>
        ((Attachment)attachment).OnPointScrubStarted(null, EventArgs.Empty);

    internal static void EndPointScrubForTest(IDisposable attachment, bool committed) =>
        ((Attachment)attachment).OnPointScrubCompleted(null, new ScrubCompletedEventArgs(committed));

    internal static IReadOnlyList<ControlRow> RowsForTest(Panel host) => [.. Descendants<ControlRow>(host)];

    internal static IReadOnlyList<Button> FooterButtonsForTest(Panel host) =>
        [.. Descendants<Inline>(host).Single(i => i.Name == FooterName).Children.OfType<Button>()];

    internal static bool FooterVisibleForTest(Panel host) => Descendants<Inline>(host).Single(i => i.Name == FooterName).Visible;

    internal static (int Left, int Right) HistogramInsetsForTest(Panel host)
    {
        var backdrop = Descendants<HistogramBackdropStack>(host).Single();
        return (backdrop.LeftInset, backdrop.RightInset);
    }

    private static IEnumerable<T> Descendants<T>(Control control)
        where T : Control
    {
        if (control is T typed)
            yield return typed;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
    }

    private sealed class Attachment : IDisposable
    {
        private readonly Panel _host;
        private readonly PropertiesPanelViewModel _model;
        private readonly StackPanel _root;
        private readonly StackPanel _formHost;
        private readonly Label _status;
        private readonly PropertyChangedEventHandler _onModelChanged;
        private readonly List<Action> _fieldHandlers = [];
        private readonly List<(SliderField Field, Slider Control)> _sliderControls = [];
        private readonly List<ControlRow> _rows = [];
        private readonly List<(CheckField Field, CheckBox Control)> _checkControls = [];
        private readonly PropertiesFooter? _footer;
        private readonly Inline _footerRow;
        private readonly List<(Button Button, Func<bool> Enabled)> _footerButtons = [];
        private readonly List<Tooltip> _footerTooltips = [];
        private Button? _clipButton;
        private Button? _visibilityButton;
        private HistogramBackdropStack? _histogramBackdrop;
        private CurveEditorControl? _curveEditor;
        private ScrubField? _pointInput;
        private ScrubField? _pointOutput;
        private bool _pointScrubbing;
        private bool _syncingPointFields;

        // Every step of the running point scrub, so its release or cancel lands after the last of them.
        private Task _pointScrubSteps = Task.CompletedTask;

        private const double CurveLevels = 255;
        private static readonly CurveChannel[] CurveChannels = Enum.GetValues<CurveChannel>();
        private long _issuedScrubSequence;
        private int _inFlightScrubCount;
        private bool _isRefreshing;
        private bool _disposed;

        public Attachment(Panel host, PropertiesPanelViewModel model, PropertiesFooter? footer)
        {
            _host = host;
            _model = model;
            _footer = footer;

            _status = new Label
            {
                Name = StatusLabelName,
                TextColor = ThemeColor.Destructive,
                FontSizeKind = FontSize.Sm,
            };
            _formHost = new StackPanel { Gap = StackGap.Md };
            _root = new StackPanel { Gap = StackGap.Md };
            _root.Add(_status);
            _root.Add(_formHost);
            _footerRow = BuildFooter();
            _root.Add(_footerRow);
            if (_footer is { } layerFooter)
                layerFooter.Layers.Changed += RefreshFooter;

            _onModelChanged = OnModelPropertyChanged;
            _model.PropertyChanged += _onModelChanged;

            _host.Add(_root);
            Rebuild();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            _model.PropertyChanged -= _onModelChanged;
            if (_footer is { } layerFooter)
                layerFooter.Layers.Changed -= RefreshFooter;
            UnsubscribeFieldHandlers();

            // The framework Slider has no capture-loss handler (a drag interrupted by capture theft,
            // disablement, or disposal mid-drag fires neither DragCompleted nor DragCancelled), so a
            // scrub left open by whatever tore this panel down would otherwise hold the document's one
            // interactive slot forever. CancelScrubAsync is a no-op when nothing is open, so firing it
            // unconditionally here is cheap and always correct — it does not chase the general framework
            // gap, only the one case this panel's own teardown can honestly answer for. The cancel
            // follows the point scrub's in-flight steps, so a step whose session is still opening
            // cannot open it after the cancel.
            var steps = _pointScrubSteps;
            _pointScrubSteps = Task.CompletedTask;
            _pointScrubbing = false;
            _ = CancelLiveScrubForTeardown(steps);

            _host.Remove(_root);
        }

        private async Task CancelLiveScrubForTeardown(Task steps)
        {
            try
            {
                await steps.ConfigureAwait(true);
                await _model.CancelScrubAsync().ConfigureAwait(true);
            }
            catch
            {
                // Nothing is left to report a teardown-time fault to; the panel is already gone.
            }
        }

        /// <summary>
        /// Reacts to BOTH <see cref="PropertiesPanelViewModel.Kind"/> and
        /// <see cref="PropertiesPanelViewModel.Fields"/> changing — neither alone is sufficient.
        /// <see cref="PropertiesPanelViewModel.Select"/> assigns Layer, Kind, Parameters and Fields in
        /// that order, and <see cref="INotifyPropertyChanged.PropertyChanged"/> fires synchronously per
        /// assignment, so a Kind-triggered <see cref="Rebuild"/> can run before Fields has been updated
        /// to match. Fields alone is not sufficient either: <see cref="AdjustmentFormSpec.Fields"/>
        /// returns the SAME cached <see cref="System.Collections.Immutable.ImmutableArray{T}"/> instance for a given kind on every
        /// call, and an empty one compares equal to another empty one too (e.g. the very first Select of
        /// an Invert layer, going from the model's own empty-by-default Fields to Invert's equally-empty
        /// table) — <c>ObservableObject.Set</c> raises nothing when the new value already
        /// equals the old one, so Fields can silently no-op on a genuine selection. Kind fires first and
        /// catches that case (Fields happens to already hold the right — possibly stale but
        /// coincidentally correct — content whenever Kind's OWN Set also no-ops); Fields fires last and
        /// corrects whatever Kind's early, sometimes-stale rebuild got wrong whenever the two kinds'
        /// field tables actually differ. Together they cover every case the given tests exercise, at the
        /// cost of an extra harmless rebuild pass on an ordinary kind change.
        ///
        /// <para>Re-selecting a DIFFERENT layer of the SAME kind is the gap those two alone leave: Kind's
        /// and Fields' Sets both no-op (both compare equal to their previous cached value), so neither of
        /// the two cases above fires — only <see cref="PropertiesPanelViewModel.Parameters"/> does, since
        /// it holds a fresh record every Select. <see cref="RefreshValues"/> is what answers that case: a
        /// VALUE refresh of the controls already on screen rather than a full <see cref="Rebuild"/>. A
        /// full rebuild would be wrong here for a second reason beyond being unnecessary — Parameters
        /// also changes on every ordinary scrub step (<c>PropertiesPanelViewModel.ScrubToAsync</c> writes
        /// it back after each accepted engine edit), and rebuilding the form out from under a live drag
        /// would tear down the very slider the person's mouse is on.</para>
        /// </summary>
        private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(PropertiesPanelViewModel.Kind):
                case nameof(PropertiesPanelViewModel.Fields):
                    Rebuild();
                    break;
                case nameof(PropertiesPanelViewModel.Parameters):
                    // While a scrub write is in flight, FireScrub's own continuation is what decides
                    // whether to apply this — see its remarks. Reacting here too would apply whichever
                    // reply happens to land, in WHATEVER order it lands, which is the out-of-order-reply
                    // hazard itself. Outside a scrub (e.g. AdjustmentSelectionBinder's Select on a
                    // reselect), nothing gates this, matching the ordinary case below.
                    if (_inFlightScrubCount == 0)
                        RefreshValues();
                    break;
                case nameof(PropertiesPanelViewModel.Layer):
                    // The precise "selection changed to a different layer" signal (task 11): unlike
                    // Kind/Fields, Layer changes on EVERY genuine reselect, including a same-kind reselect
                    // where the new layer happens to carry the exact same parameter VALUES as the old one
                    // (e.g. two untouched Levels layers) — a case Parameters' own equality check would
                    // otherwise no-op on, leaving the histogram showing the layer that is no longer
                    // selected. Guarded the same way RefreshValues is: Layer never actually moves mid-drag
                    // (AdjustmentSelectionBinder releases any live scrub before it changes the selection),
                    // but gating here costs nothing and keeps this in step with that rule regardless.
                    if (_inFlightScrubCount == 0)
                        RefreshHistogramForSelectionChange();
                    RefreshFooter();
                    break;
                case nameof(PropertiesPanelViewModel.Histogram):
                case nameof(PropertiesPanelViewModel.HistogramIsPreviewQuality):
                    ApplyHistogramToVisuals();
                    break;
            }
        }

        /// <summary>
        /// Asks for a fresh histogram when the currently selected kind actually shows one (task 11).
        /// Fire-and-forget like every other model-driven request this view issues — a fault here reaches
        /// the status line the same way a scrub fault does, and never a thrown exception out of a
        /// property-changed handler or an event callback. Called directly after a commit (once per whole
        /// gesture — see <see cref="FireRelease"/>); a selection change instead goes through
        /// <see cref="RefreshHistogramForSelectionChange"/>, which dedupes it.
        /// </summary>
        private void RefreshHistogram()
        {
            if (!_model.ShowsHistogramUnderlay)
                return;
            Fire(() => _model.RefreshHistogramAsync());
        }

        /// <summary>
        /// The (Layer, Kind) pair this attachment last asked a histogram for on account of a SELECTION
        /// change, as opposed to a commit — <see langword="null"/> once nothing is selected. Exists
        /// because one <see cref="PropertiesPanelViewModel.Select"/> call can raise Layer, then a Kind- or
        /// Fields-triggered <see cref="Rebuild"/> (sometimes both — see <see cref="OnModelPropertyChanged"/>'s
        /// own remarks on that "extra harmless rebuild pass"), each a plausible place to ask again: without
        /// this, a single reselect would fire the same request two or three times over.
        /// </summary>
        private (LayerId Layer, AdjustmentKind Kind)? _lastHistogramSelection;

        /// <summary>
        /// The single funnel both selection-change signals (the <see cref="PropertiesPanelViewModel.Layer"/>
        /// case below and the end of <see cref="Rebuild"/>) go through, so a reselect asks the engine
        /// exactly once no matter which of Layer/Kind/Fields happened to fire for it.
        ///
        /// <para>Reading <see cref="PropertiesPanelViewModel.Kind"/> at the <c>Layer</c> case's call site
        /// can still be one property-assignment stale — <c>Select</c> sets Layer before Kind — so a
        /// reselect that also changes AWAY from a histogram-showing kind can fire one request that turns
        /// out unwanted once Kind catches up moments later (harmlessly dropped: nothing consumes it, since
        /// the Kind-triggered <see cref="Rebuild"/> that follows tears down whichever backdrop or curve
        /// editor would have shown it). The reverse direction — reselecting INTO a histogram-showing kind
        /// — is exactly right, because by the time <see cref="Rebuild"/> itself calls this, Kind has
        /// already caught up.</para>
        /// </summary>
        private void RefreshHistogramForSelectionChange()
        {
            if (_model.Layer is not { } layer || _model.Kind is not { } kind)
            {
                _lastHistogramSelection = null;
                return;
            }
            var current = (layer, kind);
            if (_lastHistogramSelection == current)
                return;
            _lastHistogramSelection = current;
            RefreshHistogram();
        }

        /// <summary>
        /// Pushes the model's current histogram into whichever underlay is actually on screen — at most
        /// one of the two is non-null for any given kind. Never opens a scrub: both underlays only
        /// repaint on assignment, exactly like <see cref="CurveEditorControl.Model"/>'s own write-back.
        /// </summary>
        private void ApplyHistogramToVisuals()
        {
            if (_curveEditor is { } curve)
            {
                curve.Histogram = _model.Histogram;
                curve.HistogramIsPreviewQuality = _model.HistogramIsPreviewQuality;
            }
            if (_histogramBackdrop is { } backdrop)
            {
                backdrop.Histogram = _model.Histogram;
                backdrop.IsPreviewQuality = _model.HistogramIsPreviewQuality;
            }
        }

        /// <summary>
        /// Pushes <see cref="PropertiesPanelViewModel.Parameters"/>'s current values into the controls
        /// already on screen, without touching the tree — see the remarks on
        /// <see cref="OnModelPropertyChanged"/> for why a value push and not a <see cref="Rebuild"/>.
        ///
        /// <para>Skips whichever slider <see cref="Control.IsPressed"/> reports as under an active mouse
        /// drag: that slider's own gesture drives <see cref="PropertiesPanelViewModel.Parameters"/> here
        /// in the first place (every step re-enters through <c>ScrubFieldAsync</c>), and the engine's
        /// round trip can resolve after the person's pointer has already moved further — writing that
        /// answer back into the live thumb would snap it backward under their own drag. Every other
        /// control on the same form gets the fresh value unconditionally: nothing else is fighting for
        /// it, and <see cref="Slider.Value"/>'s own setter already no-ops when the value hasn't actually
        /// moved.</para>
        ///
        /// <para>Guarded against <see cref="InvalidCastException"/>: Parameters can briefly hold a
        /// record for the NEW kind while the controls on screen still belong to the OLD one — Select
        /// assigns Kind, then Parameters, then Fields, each raising synchronously, so a Kind-triggered
        /// Rebuild only replaces the controls once Fields (the last of the three) fires. A field's own
        /// <c>Get</c> casts to its kind's parameter type (<see cref="AdjustmentFormSpec"/>), so calling
        /// an old field against a new kind's record throws for that one instant — harmlessly, since the
        /// Fields-triggered Rebuild moments later within the same Select() call replaces these controls
        /// with ones that match. Any other fault is real and is reported the same way a live scrub's own
        /// fault is, on <see cref="Fire"/>'s path.</para>
        ///
        /// <para>Sets <see cref="_isRefreshing"/> for the whole write-back (fix round 2): a value pushed
        /// here that genuinely differs from what a control currently shows — the exact same-kind
        /// reselection case this method exists for — fires that control's own change event
        /// (<c>ValueChanged</c>/<c>CheckedChanged</c>) exactly as a real drag or click would.
        /// Un-suppressed, that event reaches <see cref="FireScrub"/> and opens a genuine interactive
        /// session on the newly selected layer that nothing ever releases — the document's one
        /// interactive slot stays held until the NEXT selection change happens to release it, which
        /// reads to a person as the whole application hanging on the next drag. This is a write-back the
        /// panel makes because the document changed, not a gesture a person made, so it must never be
        /// able to start one. A single flag checked at <see cref="FireScrub"/>'s own entry covers both
        /// control kinds uniformly (and any added later) — the per-control equality check this
        /// superseded only ever stopped <c>CheckBox</c>'s own runaway recursion, not the session leak,
        /// and stopped it by accident.</para>
        /// </summary>
        private void RefreshValues()
        {
            if (_model.Parameters is not { } parameters)
                return;
            _isRefreshing = true;
            try
            {
                foreach (var (field, slider) in _sliderControls)
                    if (!slider.IsPressed)
                        slider.Value = field.Get(parameters);
                foreach (var (field, box) in _checkControls)
                    box.IsChecked = field.Get(parameters);
            }
            catch (InvalidCastException)
            {
                // See the remarks above: a transient Kind/Fields race, corrected within the same
                // Select() call by the Rebuild the Fields change triggers right after this one runs.
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        /// <summary>
        /// Rebuilds the whole form when the selected kind changes. Rebuilding rather than reconciling: an
        /// adjustment form is at most eleven controls, the kinds have nothing structural in common, and a
        /// reconciler would be more code than the thing it optimizes.
        /// </summary>
        private void Rebuild()
        {
            UnsubscribeFieldHandlers();
            ClearFormHost();
            _sliderControls.Clear();
            _rows.Clear();
            _checkControls.Clear();
            _histogramBackdrop = null;
            _curveEditor = null;
            _pointInput = null;
            _pointOutput = null;
            _pointScrubbing = false;
            _pointScrubSteps = Task.CompletedTask;
            RefreshFooter();

            if (_model.Kind is null)
            {
                _formHost.Add(new Label { Text = "Select an adjustment layer to edit it.", TextColor = ThemeColor.Muted });
                return;
            }

            // Every field lands in _formHost UNLESS a HistogramField has switched the target to a
            // backdrop stack — the fields after it (Levels' five sliders) then land INSIDE that stack
            // instead, so the box-model paint pipeline (background -> OnPaintContent -> children) paints
            // the histogram before they do, putting it visually behind them without making it a control
            // of its own.
            //
            // The backdrop is built OFF the tree and only Add()ed to _formHost once every slider has
            // already landed inside it (below), never the other way around: ContainerControl.Add ends
            // with a LOCAL PerformLayout() on the container just grown, plus RequestHostLayoutIfNeeded,
            // a re-measure walk-up that fires while that container's OWN size is still zero and again
            // whenever its content outgrows the size it currently has. Attaching an EMPTY backdrop to
            // _formHost first would measure it at zero height and then grow it one slider at a time,
            // paying a host walk-up per slider to arrive where a single measure would have landed.
            // Populating it first means _formHost sees its TRUE, final height the one time it measures
            // it at all.
            Panel target = _formHost;
            HistogramBackdropStack? pendingBackdrop = null;

            foreach (var field in _model.Fields)
            {
                switch (field)
                {
                    case SliderField slider:
                        target.Add(BuildSlider(slider));
                        break;
                    case CheckField check:
                        target.Add(BuildCheck(check));
                        break;
                    case CurveField curve:
                        target.Add(BuildCurve(curve));
                        break;
                    case HistogramField:
                        // Curves paints its own histogram inside CurveEditorControl (see BuildCurve) —
                        // its plot is one custom control, not a stack of framework controls, so
                        // there is nothing here for a backdrop to sit behind. Every other kind that asks
                        // for a HistogramField (Levels) routes its remaining fields onto the backdrop.
                        if (_model.Kind != AdjustmentKind.Curves)
                        {
                            pendingBackdrop = new HistogramBackdropStack { Gap = StackGap.Md };
                            _histogramBackdrop = pendingBackdrop;
                            target = pendingBackdrop;
                        }
                        break;
                }
            }

            // One label column for every row, inside the backdrop or not (v0.32, D72), and the histogram
            // painted under the slider column only, so it lines up with the tracks it describes.
            int labelWidth = ControlRowGroup.AlignRows(_rows);
            if (pendingBackdrop is not null)
            {
                pendingBackdrop.LeftInset = labelWidth;
                pendingBackdrop.RightInset = ValueField.DefaultWidth;
                _formHost.Add(pendingBackdrop);
            }

            ApplyHistogramToVisuals();
            // Covers the OTHER selection-change shape the Layer-change handler's stale-Kind read can
            // miss: switching INTO a histogram-showing kind (Kind is still the OLD, non-showing kind at
            // the moment Layer's own event fires, since Select assigns Layer before Kind). By the time
            // Rebuild runs — for a Kind or a Fields change alike — _model.Kind already holds the NEW
            // value, so ShowsHistogramUnderlay here is always current. Deduped the same way the Layer
            // case is, so the "extra harmless rebuild pass" (see OnModelPropertyChanged's own remarks)
            // never turns into a second histogram request for the one reselect that triggered both.
            RefreshHistogramForSelectionChange();
        }

        private void ClearFormHost()
        {
            // Panel/ContainerControl has no Clear(): removing while enumerating Children would mutate
            // the collection out from under the loop, so the snapshot is taken first.
            foreach (var child in _formHost.Children.ToArray())
                _formHost.Remove(child);
        }

        /// <summary>
        /// One row: label, slider, value (v0.32, D72). A typed value sets the slider with no drag under it,
        /// which <c>OnChanged</c> below scrubs and releases in one go: one history entry. A range spanning
        /// zero fills from zero and shows its sign.
        /// </summary>
        private ControlRow BuildSlider(SliderField field)
        {
            bool twoSided = field.Min < 0 && field.Max > 0;
            var slider = new PanelSlider
            {
                Name = field.Label,
                Min = field.Min,
                Max = field.Max,
                Step = field.Step,
                Value = _model.Parameters is { } p ? field.Get(p) : field.Min,
                FillOrigin = twoSided ? 0 : null,
            };

            // Each of the three is a distinct outcome and they must not be collapsed: a change opens or
            // advances the session, a release commits exactly one history entry, and Escape rolls back
            // without writing one. Escape reaching only ValueChanged would leave the session open
            // forever, holding the document's single interactive slot against every later scrub and
            // transform drag.
            // A drag STEP or a keyboard nudge — the framework Slider raises the SAME event for both and
            // gives no way to tell them apart by event: arrow keys set Value and raise no drag
            // terminator at all (Slider.OnKeyDown). Control.IsPressed is the discriminator; it is set
            // only while a mouse drag holds the thumb.
            //
            // Without this a nudge opened a session that no DragCompleted ever closed, holding the
            // document's SINGLE interactive slot — and with it every later brush stroke, transform drag
            // and adjustment scrub — for the rest of the document's life. Committing at the end of a
            // change with no drag under it is also the right history shape: one nudge, one entry.
            void OnChanged(double value)
            {
                bool dragging = slider.IsPressed;
                _ = FireScrub(async () =>
                {
                    await _model.ScrubFieldAsync(field, value).ConfigureAwait(true);
                    if (dragging)
                        return;
                    // The same pair FireRelease runs, sequenced behind this change rather than racing
                    // it: releasing before the scrub the person just made had landed would commit the
                    // value before it.
                    await _model.ReleaseAsync().ConfigureAwait(true);
                    RefreshHistogram();
                });
            }
            void OnCompleted(double _) => FireRelease();
            void OnCancelled() => Fire(() => _model.CancelScrubAsync());

            slider.ValueChanged += OnChanged;
            slider.DragCompleted += OnCompleted;
            slider.DragCancelled += OnCancelled;
            _fieldHandlers.Add(() =>
            {
                slider.ValueChanged -= OnChanged;
                slider.DragCompleted -= OnCompleted;
                slider.DragCancelled -= OnCancelled;
            });
            _sliderControls.Add((field, slider));
            var row = ControlRow.ForSlider(field.Label, slider, new ValueFormat("", field.Step < 1 ? 2 : 0, Signed: twoSided));
            _rows.Add(row);
            return row;
        }

        /// <summary>
        /// The curve control reads and writes <see cref="PropertiesPanelViewModel.Curves"/> directly
        /// (not a value snapshot like a slider's), so — unlike <see cref="BuildSlider"/> — there is
        /// nothing to push back into it from <see cref="RefreshValues"/>: the control repaints itself
        /// whenever any of the four channel models changes, including a reselect's own
        /// <see cref="CurvesEditorState.LoadFrom"/>, entirely on its own (see
        /// <c>CurveEditorControl.OnModelChanged</c>). That subscription deliberately never raises
        /// <see cref="CurveEditorControl.Edited"/>, so a write-back from a reselect can never be
        /// mistaken for a person's drag and open a session nothing would close — the same hazard
        /// <see cref="RefreshValues"/>'s own remarks describe for sliders, avoided here by construction
        /// rather than by an <see cref="_isRefreshing"/> check.
        /// </summary>
        private StackPanel BuildCurve(CurveField field)
        {
            var control = new CurveEditorControl
            {
                Name = field.Label,
                Model = _model.Curves,
                FillWidth = true,
                AxisBars = true,
                Histogram = _model.Histogram,
                HistogramIsPreviewQuality = _model.HistogramIsPreviewQuality,
            };
            _curveEditor = control;

            void OnEdited() => _ = FireScrub(() => _model.ScrubCurvesAsync());
            void OnFinished() => FireRelease();
            void OnCancelled() => Fire(() => _model.CancelScrubAsync());
            void OnSelectionChanged() => SyncPointFields();

            control.Edited += OnEdited;
            control.EditFinished += OnFinished;
            control.EditCancelled += OnCancelled;
            control.SelectionChanged += OnSelectionChanged;
            var curves = _model.Curves;
            curves.Composite.Changed += SyncPointFields;
            curves.Red.Changed += SyncPointFields;
            curves.Green.Changed += SyncPointFields;
            curves.Blue.Changed += SyncPointFields;
            _fieldHandlers.Add(() =>
            {
                control.Edited -= OnEdited;
                control.EditFinished -= OnFinished;
                control.EditCancelled -= OnCancelled;
                control.SelectionChanged -= OnSelectionChanged;
                curves.Composite.Changed -= SyncPointFields;
                curves.Red.Changed -= SyncPointFields;
                curves.Green.Changed -= SyncPointFields;
                curves.Blue.Changed -= SyncPointFields;
            });

            var body = new StackPanel { Gap = StackGap.Xs };
            body.Add(BuildCurveChannels(control));
            body.Add(control);
            body.Add(BuildPointFields());
            SyncPointFields();
            return LabeledField(field.Label, body);
        }

        /// <summary>
        /// RGB (the composite curve), Red, Green, Blue (spec §6.4), bound to <see cref="CurvesEditorState.ActiveChannel"/>. A pick
        /// is not an edit; it drops the selected point, which belongs to the previous channel's curve.
        /// </summary>
        private CurveChannelPicker BuildCurveChannels(CurveEditorControl curve)
        {
            var channels = new CurveChannelPicker { Name = CurveChannelsName, SizeVariant = FontSize.Sm };
            foreach (var channel in CurveChannels)
                channels.AddItem(channel == CurveChannel.Composite ? "RGB" : LayersPanelView.DisplayNameOf(channel));
            channels.SelectedIndex = (int)_model.Curves.ActiveChannel;

            void OnPicked(int index)
            {
                if (index < 0 || index >= CurveChannels.Length)
                    return;
                _model.Curves.ActiveChannel = CurveChannels[index];
                curve.SelectedPoint = null;
                curve.Invalidate();
                SyncPointFields();
            }

            channels.SelectionChanged += OnPicked;
            _fieldHandlers.Add(() => channels.SelectionChanged -= OnPicked);
            return channels;
        }

        /// <summary>The selected point's Input and Output, 0 to 255, side by side.</summary>
        private UniformGrid BuildPointFields()
        {
            var grid = new UniformGrid { Columns = 2, HSpacing = ThemeManager.Current.SpacingSm };
            _pointInput = PointField(PointInputName);
            _pointOutput = PointField(PointOutputName);
            grid.Add(_pointInput);
            grid.Add(_pointOutput);
            return grid;
        }

        private ScrubField PointField(string label)
        {
            var field = new ScrubField
            {
                Name = label,
                Label = label,
                Size = ScrubFieldSize.Sm,
                Min = 0,
                Max = CurveLevels,
                Step1 = 1,
            };
            field.ValueChanged += OnPointFieldChanged;
            field.ScrubStarted += OnPointScrubStarted;
            field.ScrubCompleted += OnPointScrubCompleted;
            _fieldHandlers.Add(() =>
            {
                field.ValueChanged -= OnPointFieldChanged;
                field.ScrubStarted -= OnPointScrubStarted;
                field.ScrubCompleted -= OnPointScrubCompleted;
            });
            return field;
        }

        /// <summary>
        /// Shows the selected point in the fields, or disables them when none is selected. A selection whose
        /// point is gone (a reselect reloads the curve with fresh ids) is cleared, which lands back here. While a
        /// scrub runs the fields are the source, so nothing is written into them.
        /// </summary>
        private void SyncPointFields()
        {
            if (_curveEditor is not { } curve || _pointInput is not { } input || _pointOutput is not { } output)
                return;
            PointD? position = null;
            if (curve.SelectedPoint is { } id)
            {
                foreach (var (pointId, at) in _model.Curves.Active.Points)
                    if (pointId == id)
                        position = at;
                if (position is null)
                {
                    curve.SelectedPoint = null;
                    return;
                }
            }

            input.Enabled = position is not null;
            output.Enabled = position is not null;
            if (position is not { } point || _pointScrubbing)
                return;
            _syncingPointFields = true;
            try
            {
                input.Value = Math.Round(point.X * CurveLevels);
                output.Value = Math.Round(point.Y * CurveLevels);
            }
            finally
            {
                _syncingPointFields = false;
            }
        }

        /// <summary>
        /// Moves the selected point to the fields' values. Inside a scrub this is one step of its session;
        /// otherwise (a typed value, a key step) it is a whole gesture, scrubbed and released together.
        /// </summary>
        private void OnPointFieldChanged(double newValue)
        {
            if (
                _syncingPointFields
                || _curveEditor is not { } curve
                || curve.SelectedPoint is not { } id
                || _pointInput is not { } input
                || _pointOutput is not { } output
            )
                return;
            if (!_model.Curves.Active.MovePoint(id, new PointD(input.Value / CurveLevels, output.Value / CurveLevels)))
                return;

            if (_pointScrubbing)
            {
                _pointScrubSteps = Task.WhenAll(_pointScrubSteps, FireScrub(() => _model.ScrubCurvesAsync()));
                return;
            }
            _ = FireScrub(async () =>
            {
                await _model.ScrubCurvesAsync().ConfigureAwait(true);
                await _model.ReleaseAsync().ConfigureAwait(true);
                RefreshHistogram();
            });
        }

        internal void OnPointScrubStarted(object? sender, EventArgs e) => _pointScrubbing = true;

        /// <summary>
        /// Ends the point scrub after its last step has landed: a release when it was committed, a cancel when
        /// Escape or a lost capture ended it (the field has already restored its value, which put the point back).
        /// </summary>
        internal void OnPointScrubCompleted(object? sender, ScrubCompletedEventArgs e)
        {
            if (!_pointScrubbing)
                return;
            _pointScrubbing = false;
            var steps = _pointScrubSteps;
            _pointScrubSteps = Task.CompletedTask;
            if (e.Committed)
                Fire(async () =>
                {
                    await steps.ConfigureAwait(true);
                    await _model.ReleaseAsync().ConfigureAwait(true);
                    RefreshHistogram();
                });
            else
                Fire(async () =>
                {
                    await steps.ConfigureAwait(true);
                    await _model.CancelScrubAsync().ConfigureAwait(true);
                });
            SyncPointFields();
        }

        /// <summary>
        /// Clip to the layer below, visibility, reset, delete (spec §6.4). A layer command the host's features lack
        /// has no button, as in the Layers footer; without a <see cref="PropertiesFooter"/> the layer buttons are
        /// built and stay disabled.
        /// </summary>
        private Inline BuildFooter()
        {
            var row = new Inline { Name = FooterName, Gap = StackGap.Xs };
            var actions = _footer?.Actions;

            Button Add(
                string name,
                IconKind icon,
                string tip,
                CommandId? command,
                string? description,
                Action run,
                Func<bool> enabled
            )
            {
                var button = new Button
                {
                    Name = name,
                    Icon = icon,
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Command = new RelayCommand(run),
                };
                _footerTooltips.Add(
                    command is { } id
                        ? EditorTooltips.Command(button, id, tip)
                        : EditorTooltips.Rich(button, tip, null, description)
                );
                _footerButtons.Add((button, enabled));
                row.Add(button);
                return button;
            }

            if (actions?.Has(CommandId.ClipToBelow) ?? true)
                _clipButton = Add(
                    "ClipToBelow",
                    IconKind.CornerLeftDown,
                    "Clip to Layer Below",
                    CommandId.ClipToBelow,
                    null,
                    () => actions?.Invoke(CommandId.ClipToBelow),
                    () => actions is { } a && SelectedRow() is not null && a.CanExecute(CommandId.ClipToBelow)
                );
            _visibilityButton = Add(
                "Visibility",
                IconKind.Eye,
                "Visibility",
                null,
                "Shows or hides this adjustment's effect.",
                ToggleSelectedVisibility,
                () => SelectedRow() is not null
            );
            Add(
                "Reset",
                IconKind.RotateCcw,
                "Reset",
                null,
                "Puts this adjustment's values back to their defaults.",
                ResetSelected,
                () => _model.Kind is not null
            );
            if (actions?.Has(CommandId.DeleteLayer) ?? true)
                Add(
                    "Delete",
                    IconKind.Trash2,
                    "Delete Layer",
                    CommandId.DeleteLayer,
                    null,
                    () => actions?.Invoke(CommandId.DeleteLayer),
                    () => actions is { } a && a.CanExecute(CommandId.DeleteLayer)
                );
            return row;
        }

        /// <summary>The shown layer's row, or null without a footer or when the rows do not hold it.</summary>
        private LayerRowInfo? SelectedRow()
        {
            if (_footer is not { } footer || _model.Layer is not { } layer)
                return null;
            foreach (var row in footer.Layers.Rows)
                if (row.Id == layer)
                    return row;
            return null;
        }

        private void ToggleSelectedVisibility()
        {
            if (_footer is { } footer && _model.Layer is { } layer)
                Fire(() => footer.ToggleVisibility(layer));
        }

        private void ResetSelected() =>
            Fire(async () =>
            {
                if (await _model.ResetAsync().ConfigureAwait(true))
                    RefreshHistogram();
            });

        /// <summary>Shows the footer for a selected adjustment and brings its buttons to the shown layer's state.</summary>
        private void RefreshFooter()
        {
            _footerRow.Visible = _model.Kind is not null;
            foreach (var (button, enabled) in _footerButtons)
                button.Enabled = enabled();
            var row = SelectedRow();
            if (_visibilityButton is { } visibility)
                visibility.Icon = row is { IsVisible: false } ? IconKind.EyeOff : IconKind.Eye;
            if (_clipButton is { } clip)
                clip.Variant = row is { ClipsToBelow: true } ? ButtonVariant.Secondary : ButtonVariant.Ghost;
        }

        /// <summary>A checkbox click is a whole gesture: it scrubs and releases together.</summary>
        private CheckBox BuildCheck(CheckField field)
        {
            var box = new CheckBox
            {
                Name = field.Label,
                Text = field.Label,
                IsChecked = _model.Parameters is { } p && field.Get(p),
            };

            void OnToggled(bool value) =>
                _ = FireScrub(async () =>
                {
                    await _model.ScrubCheckAsync(field, value).ConfigureAwait(true);
                    await _model.ReleaseAsync().ConfigureAwait(true);
                    RefreshHistogram();
                });

            box.CheckedChanged += OnToggled;
            _fieldHandlers.Add(() => box.CheckedChanged -= OnToggled);
            _checkControls.Add((field, box));
            return box;
        }

        /// <summary>
        /// A scrub must never crash the shell: an unhandled faulted task on a UI event handler tears the
        /// window down at the exact moment someone is editing. Faults are swallowed to the panel's own
        /// status line rather than propagated, which is SaveCoordinator's rule applied here.
        /// </summary>
        private void Fire(Func<Task> work)
        {
            _ = RunAsync();

            async Task RunAsync()
            {
                try
                {
                    await work().ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    _status.Text = ex.Message;
                }
            }
        }

        /// <summary>
        /// Releases the live scrub and, once that has finished, asks for a fresh histogram (task 11):
        /// "after a commit," and — unlike <see cref="FireScrub"/>'s own continuation, which runs once per
        /// drag STEP — exactly once per whole gesture, since none of <see cref="BuildSlider"/>'s
        /// <c>DragCompleted</c>, <see cref="BuildCurve"/>'s <c>EditFinished</c>, or a checkbox toggle's own
        /// release fire more than once per drag or click.
        /// </summary>
        private void FireRelease() =>
            Fire(async () =>
            {
                await _model.ReleaseAsync().ConfigureAwait(true);
                RefreshHistogram();
            });

        /// <summary>
        /// Wraps a scrub-issuing gesture (a slider drag step, a checkbox toggle) that writes
        /// <see cref="PropertiesPanelViewModel.Parameters"/> — the kind of call <see cref="Fire"/> also
        /// runs, but with no ordering guarantee against a SIBLING call this same gesture issues moments
        /// later. <see cref="AdjustmentScrubBinder"/> awaits the engine round trip per call and has no
        /// call-ordering of its own (a pre-existing gap, not introduced here — nothing wrote
        /// <see cref="PropertiesPanelViewModel.Parameters"/> back into a live control before this
        /// version), so a real engine reply CAN resolve out of issue order: a stale reply for an EARLIER
        /// drag step landing after a LATER one has already resolved (or after release, once
        /// <see cref="Control.IsPressed"/> is no longer there to save it) would otherwise show the
        /// person a number the document does not hold.
        ///
        /// <para>Tags the gesture with a sequence number before issuing it. <see
        /// cref="OnModelPropertyChanged"/> skips its own automatic refresh entirely while ANY scrub is
        /// in flight (<c>_inFlightScrubCount &gt; 0</c>) — reacting there too would apply whichever reply
        /// happens to land, in whatever order it lands, which is the hazard itself. Only once THIS call's
        /// own await returns is the value applied, and only if no NEWER scrub was issued in the meantime
        /// (<c>mySequence == _issuedScrubSequence</c>): an older reply arriving after a newer one has
        /// already been issued is superseded and is dropped on the floor rather than shown. The
        /// underlying <see cref="PropertiesPanelViewModel.Parameters"/> record itself can still end up
        /// holding the stale value — fixing THAT ordering lives in <see cref="AdjustmentScrubBinder"/>,
        /// deliberately untouched here — but the control the person is looking at never shows it, which
        /// is what this view owns.</para>
        ///
        /// <para>Refuses to issue anything while <see cref="_isRefreshing"/> is set (fix round 2): a
        /// control's change event firing because <see cref="RefreshValues"/> just wrote the document's
        /// own value into it is not a person moving that control, and must not open an interactive
        /// session — see <see cref="RefreshValues"/>'s own remarks for the session-leak this closes.
        /// </para>
        /// </summary>
        private Task FireScrub(Func<Task> work)
        {
            if (_isRefreshing)
                return Task.CompletedTask;
            long mySequence = ++_issuedScrubSequence;
            _inFlightScrubCount++;
            return RunAsync();

            async Task RunAsync()
            {
                try
                {
                    await work().ConfigureAwait(true);
                    if (mySequence == _issuedScrubSequence)
                        RefreshValues();
                }
                catch (Exception ex)
                {
                    _status.Text = ex.Message;
                }
                finally
                {
                    _inFlightScrubCount--;
                }
            }
        }

        private void UnsubscribeFieldHandlers()
        {
            foreach (var unsubscribe in _fieldHandlers)
                unsubscribe();
            _fieldHandlers.Clear();
        }

        private static StackPanel LabeledField(string label, Control control)
        {
            var group = new StackPanel { Gap = StackGap.Xs };
            group.Add(
                new Label
                {
                    Text = label,
                    FontSizeKind = FontSize.Sm,
                    TextColor = ThemeColor.Muted,
                }
            );
            group.Add(control);
            return group;
        }
    }

    /// <summary>
    /// A plain vertical <see cref="StackPanel"/> that also paints the tonal histogram as its own background
    /// (task 11). The framework's box-model paint pipeline runs background -> border -> OnPaintContent
    /// -> children -> foreground for every control, so overriding <see cref="OnPaintContent"/> here
    /// paints the histogram BEFORE the Levels sliders <c>Attachment.Rebuild</c> adds as this stack's own
    /// children — putting it literally behind them without turning the histogram into a control of its
    /// own or introducing any overlay/z-order machinery.
    /// </summary>
    private sealed class HistogramBackdropStack : StackPanel
    {
        private HistogramData? _histogram;
        private bool _isPreviewQuality;

        public HistogramData? Histogram
        {
            get => _histogram;
            set
            {
                if (ReferenceEquals(_histogram, value))
                    return;
                _histogram = value;
                Invalidate();
            }
        }

        public bool IsPreviewQuality
        {
            get => _isPreviewQuality;
            set
            {
                if (_isPreviewQuality == value)
                    return;
                _isPreviewQuality = value;
                Invalidate();
            }
        }

        /// <summary>Left of the slider column: the rows' label column.</summary>
        public int LeftInset { get; set; }

        /// <summary>Right of the slider column: the rows' value field.</summary>
        public int RightInset { get; set; }

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            var area = new Rectangle(
                contentArea.X + LeftInset,
                contentArea.Y,
                Math.Max(0, contentArea.Width - LeftInset - RightInset),
                contentArea.Height
            );
            HistogramPainter.Paint(ctx, area, Histogram, IsPreviewQuality);
        }
    }
}
