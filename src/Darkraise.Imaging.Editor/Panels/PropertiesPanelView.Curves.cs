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

public static partial class PropertiesPanelView
{
    /// <summary>The Curves editor (spec §6.4): the plot, its channel picker and the selected point's two fields.</summary>
    private sealed partial class Attachment
    {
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
            // Without a point the last one's numbers would read as current, so the fields show none.
            input.IsBlank = position is null;
            output.IsBlank = position is null;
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
    }
}
