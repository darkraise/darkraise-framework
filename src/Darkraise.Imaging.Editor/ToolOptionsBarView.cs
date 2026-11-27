using System.ComponentModel;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Text;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;
using ShapeKind = Darkraise.Imaging.Vector.ShapeKind;

public sealed record ToolOptionsBar(Panel Root, IDisposable Attachment);

/// <summary>
/// What the Layers|Develop switcher needs to exist (spec §1.4): the registry, so the segment follows
/// whichever document is in front and re-points on a tab switch, and the way to run a command, so a
/// click goes through <see cref="CommandId.EnterDevelop"/> / <see cref="CommandId.ExitDevelop"/> exactly
/// as the Image ▸ Develop row does rather than writing the view mode behind their backs.
///
/// <para>One parameter rather than two optional ones: neither half is any use alone, and a bar handed
/// only one of them would build a switcher that could not follow the document, or follow a document it
/// could not switch.</para>
/// </summary>
public sealed record DocumentViewSwitch(
    IEditorDocuments Documents,
    Action<CommandId> Invoke,
    Func<CommandId, bool>? CanInvoke = null
);

/// <summary>
/// Projects a <see cref="ToolOptionsViewModel"/> onto a horizontal strip (FR-UI-04), rebuilt from scratch
/// on every change rather than reusing controls, since each option set is a different shape entirely.
///
/// <para>
/// Two sources feed it. Normally the strip belongs to <see cref="ToolManager.Active"/> and is rebuilt on
/// <see cref="ToolManager.ActiveChanged"/>. While an <see cref="IGestureOptionsSource"/> has a live
/// gesture, that gesture's strip takes the whole band instead — Free Transform is entered with a chord
/// rather than picked from the rail, so it can never be the active tool and its options would otherwise
/// have no way onto the screen at all.
/// </para>
/// </summary>
public static class ToolOptionsBarView
{
    /// <param name="fonts">
    /// The installed families, for the type tool's family picker. Null leaves that one control out
    /// rather than failing to build the strip: a headless suite has no reason to pay for a
    /// DirectWrite enumeration to assert an alignment combo.
    /// </param>
    /// <param name="returnFocus">
    /// Hands keyboard focus back to the canvas after a text control has committed its change. The
    /// canvas must hold focus to receive WM_CHAR, and every control here takes focus when clicked —
    /// so without this, choosing a font leaves the person typing into the font picker. Null (the
    /// headless suite) simply does not move focus, which is already where it was.
    /// </param>
    /// <param name="viewSwitch">
    /// The Layers|Develop switcher's two halves (spec §1.4). Null leaves the switcher out entirely
    /// rather than building a dead one — the headless suite has no shell to switch.
    /// </param>
    /// <param name="trailing">
    /// A control the caller owns that sits at the band's right end, left of the Layers|Develop switcher — the layout
    /// button (spec §5.4). It survives every rebuild of the band. Null leaves the place empty.
    /// </param>
    /// <param name="tools">The tool manager whose selection decides which options strip is shown.</param>
    /// <param name="gesture">
    /// The active gesture's own options, which take the whole band while one is running. Null leaves them out.
    /// </param>
    /// <param name="editGradient">Opens the gradient editor for the given options. Null leaves the editor button out.</param>
    public static ToolOptionsBar Build(
        ToolManager tools,
        IGestureOptionsSource? gesture = null,
        IFontCatalogPort? fonts = null,
        Action? returnFocus = null,
        Action<GradientOptionsViewModel>? editGradient = null,
        DocumentViewSwitch? viewSwitch = null,
        Control? trailing = null
    )
    {
        ArgumentNullException.ThrowIfNull(tools);

        var root = new Root(tools, gesture, fonts, returnFocus, editGradient, viewSwitch, trailing);
        return new ToolOptionsBar(root, new Attachment(root.Detach));
    }

    /// <summary>
    /// The band's yield (Root's remarks): options that do not fit beside the switcher leave the strip whole, from the
    /// end, for a menu behind an overflow button, so no control is ever drawn cut in half and every option stays
    /// reachable at the minimum window.
    ///
    /// <para>The cut is decided while laying out but applied one message later: re-parenting children inside a
    /// layout pass would re-enter the window's layout. Visibility is never touched, because strips drive their own
    /// controls' <see cref="Control.Visible"/> from the model; a hidden option simply counts as no width.</para>
    /// </summary>
    private sealed class OptionsStrip : Inline
    {
        private readonly List<Control> _items = [];
        private readonly StackPanel _overflowList = new() { Gap = StackGap.Sm, Align = StackAlign.Start };

        // Separators that overflow have no meaning in the menu's column, so they wait here, off the tree.
        private readonly Panel _parked = new();
        private Button? _overflowButton;
        private Tooltip? _overflowTip;
        private Popover? _overflow;
        private int _kept;
        private bool _reflowScheduled;

        // Without the clip, the frame before a deferred reflow lands would paint options over the switcher.
        protected override bool ClipsContent => true;

        public IReadOnlyList<Control> Overflowed => _overflowList.Children;

        public void Seal()
        {
            _items.AddRange(Children);
            _kept = _items.Count;
        }

        public override void PerformLayout()
        {
            base.PerformLayout();
            if (_reflowScheduled || _items.Count == 0 || Width <= 0 || KeepCountAt(Width) == _kept)
                return;
            _reflowScheduled = true;
            Darkraise.Win32UI.Core.MessageLoop.BeginInvoke(() =>
            {
                _reflowScheduled = false;
                if (!IsDisposed)
                    Reflow();
            });
        }

        public void Reflow()
        {
            int keep = KeepCountAt(Width);
            if (keep == _kept)
                return;
            _kept = keep;

            if (_overflow is { IsOpen: true })
                _overflow.IsOpen = false;
            foreach (var item in _items)
                (item.Parent as ContainerControl)?.Detach(item);
            if (_overflowButton?.Parent is not null)
                Detach(_overflowButton);

            for (int i = 0; i < _items.Count; i++)
            {
                if (i < keep)
                    Add(_items[i]);
                else if (_items[i] is Divider)
                    _parked.Add(_items[i]);
                else
                    _overflowList.Add(_items[i]);
            }
            if (keep < _items.Count)
                Add(OverflowButton());

            PerformLayout();
            Invalidate();
        }

        private int KeepCountAt(int width)
        {
            var widths = new int[_items.Count];
            for (int i = 0; i < widths.Length; i++)
                widths[i] = _items[i].Visible ? _items[i].Measure(new Size(int.MaxValue, Height)).Width : 0;
            int keep = KeepCount(widths, Tokens.SpacingSm, width - Padding.Horizontal, EditorMetrics.IconButton);
            // A separator left last would divide the options from the overflow button rather than two groups.
            while (keep > 1 && keep < _items.Count && _items[keep - 1] is Divider)
                keep--;
            return keep;
        }

        private Button OverflowButton()
        {
            if (_overflowButton is not null)
                return _overflowButton;
            _overflowButton = new Button
            {
                Name = OverflowButtonName,
                Icon = IconKind.ChevronsRight,
                Variant = ButtonVariant.Ghost,
                Width = EditorMetrics.IconButton,
                Height = EditorMetrics.IconButton,
            };
            _overflowTip = new Tooltip { Target = _overflowButton, Text = "More options" };
            _overflow = new Popover
            {
                Placement = PopoverPlacement.BottomEnd,
                ContentInsets = new Padding(Tokens.SpacingSm),
                Target = _overflowButton,
                Content = _overflowList,
            };
            return _overflowButton;
        }

        protected override void OnDisposing()
        {
            if (_overflow is { IsOpen: true })
                _overflow.IsOpen = false;
            foreach (var child in _overflowList.Children.ToArray())
                _overflowList.Remove(child);
            foreach (var child in _parked.Children.ToArray())
                _parked.Remove(child);
            if (_overflowButton is { Parent: null })
                _overflowButton.Dispose();
            _overflowTip?.Dispose();
            _overflow?.Dispose();
            base.OnDisposing();
        }
    }

    /// <summary>How many leading options fit in <paramref name="available"/>: all of them when they fit outright,
    /// otherwise the longest prefix that leaves room for the overflow button, and never fewer than the tool chip.
    /// An option of width 0 is hidden and takes no gap.</summary>
    internal static int KeepCount(IReadOnlyList<int> widths, int gap, int available, int overflowWidth)
    {
        int total = 0;
        bool any = false;
        foreach (int w in widths)
        {
            if (w == 0)
                continue;
            total += (any ? gap : 0) + w;
            any = true;
        }
        if (total <= available)
            return widths.Count;

        int used = 0;
        any = false;
        for (int i = 0; i < widths.Count; i++)
        {
            if (widths[i] == 0)
                continue;
            int next = used + (any ? gap : 0) + widths[i];
            if (next + gap + overflowWidth > available)
                return Math.Max(i, 1);
            used = next;
            any = true;
        }
        return widths.Count;
    }

    public const string OverflowButtonName = "options-overflow";

    /// <summary>
    /// A real <see cref="Control"/>, not a bare <see cref="Inline"/> built by a free function: it PINS its
    /// own <see cref="Control.Height"/> to what a populated strip measures, once, at construction, rather
    /// than leaving it to whatever the current tool's content happens to need.
    ///
    /// <para>
    /// Docked <see cref="Darkraise.Win32UI.Layout.DockPosition.Top"/>, this strip's height is exactly what
    /// the canvas below loses. Left unpinned, entering Develop, which empties the options, would shrink it and —
    /// worse, for any tool the DOCUMENT's own auto-fit view is still following — the resize would refit the
    /// picture to the canvas's new bounds, changing its on-screen scale for a reason that has nothing to do
    /// with the picture. Pinning the height keeps this strip the constant band a real toolbar is: full or
    /// blank, the canvas never moves because of it.
    /// </para>
    ///
    /// <para>
    /// <b>A dock, not a row.</b> The band holds at most two children — the tool's own options, and the
    /// Layers|Develop switcher — and the switcher is docked <see cref="DockPosition.Right"/> while the
    /// options take whatever is left. A horizontal <c>StackLayout</c> cannot express that: it lays
    /// children out in order at their full desired widths and only ever distributes the SLACK
    /// (<c>free = Max(mainTotal - desiredMain, 0)</c>), so a strip wider than the window leaves no slack,
    /// no gap is inserted, and the last child — the switcher — is the one that runs off the right edge
    /// into <see cref="ClipsContent"/>. Docking inverts the priority: <c>DockLayout</c> takes the
    /// switcher's own width off the band first and clamps it to the band, so the switcher survives at
    /// every window width and the options are what yield. Losing a trailing tool option to a narrow
    /// window is a nuisance; losing a navigation control is a spec §4.2 dead end.
    /// </para>
    /// </summary>
    private sealed class Root : DockPanel
    {
        private readonly ToolManager _tools;
        private readonly IGestureOptionsSource? _gesture;
        private readonly IFontCatalogPort? _fonts;
        private readonly Action? _returnFocus;

        /// <summary>
        /// Opens the stop editor. Threaded from the builder the way <see cref="_returnFocus"/> is,
        /// because a dialog needs the host window and a static strip builder has none — and without a
        /// way to open it the editor would be exactly the unreachable, complete-but-callerless code
        /// this version exists to stop shipping.
        /// </summary>
        private readonly Action<GradientOptionsViewModel>? _editGradient;

        private readonly DocumentViewSwitch? _viewSwitch;
        private readonly Control? _trailing;

        private Attachment? _optionsAttachment;
        private Attachment? _modeAttachment;
        private Attachment? _switcherAttachment;
        private Action? _syncAvailability;
        private EditorDocument? _watched;

        public void SyncAvailability() => _syncAvailability?.Invoke();

        public Root(
            ToolManager tools,
            IGestureOptionsSource? gesture,
            IFontCatalogPort? fonts,
            Action? returnFocus,
            Action<GradientOptionsViewModel>? editGradient,
            DocumentViewSwitch? viewSwitch,
            Control? trailing
        )
        {
            _tools = tools;
            _gesture = gesture;
            _fonts = fonts;
            _returnFocus = returnFocus;
            _editGradient = editGradient;
            _viewSwitch = viewSwitch;
            _trailing = trailing;
            // The GUI layout check exempts the band by this name: it clips its content on purpose.
            Name = "options-band";
            // DockPanel's own default, restated because Rebuild depends on it: the options container is
            // added LAST and so is the child that fills whatever the switcher left.
            LastChildFill = true;
            Height = MeasureStripHeight();
            Watch(_viewSwitch?.Documents.Active);
            Rebuild();
            _tools.ActiveChanged += OnActiveChanged;
            if (_gesture is not null)
                _gesture.OptionsChanged += OnActiveChanged;
            // A tab switch changes WHICH workspace the switcher must follow, not just what it shows, so
            // the strip is rebuilt rather than re-read: the segment's subscription has to move with it.
            if (_viewSwitch is not null)
                _viewSwitch.Documents.ActiveChanged += OnDocumentsActiveChanged;
        }

        public void Detach()
        {
            _tools.ActiveChanged -= OnActiveChanged;
            if (_gesture is not null)
                _gesture.OptionsChanged -= OnActiveChanged;
            if (_viewSwitch is not null)
                _viewSwitch.Documents.ActiveChanged -= OnDocumentsActiveChanged;
            Watch(null);
            DisposeOptionAttachments();
            _switcherAttachment?.Dispose();
            _switcherAttachment = null;
        }

        // Pinning Height stops the CANVAS from moving, but says nothing about a tool whose options
        // outgrow this band — Inline centres its children on the cross axis, so without this a strip
        // too tall for the reserved height would paint outside it in both directions, over the tab
        // strip above and the canvas below, rather than simply being cropped to the band it was given.
        protected override bool ClipsContent => true;

        private void OnActiveChanged(object? sender, EventArgs e) => Rebuild();

        private void OnDocumentsActiveChanged(object? sender, EventArgs e)
        {
            Watch(_viewSwitch?.Documents.Active);
            Rebuild();
        }

        private void Watch(EditorDocument? document)
        {
            if (ReferenceEquals(_watched, document))
                return;
            if (_watched is not null)
                _watched.PropertyChanged -= OnWatchedChanged;
            _watched = document;
            if (_watched is not null)
                _watched.PropertyChanged += OnWatchedChanged;
        }

        // Only the options are rebuilt: the switcher's own click sets the view mode synchronously, and
        // removing the switcher here would dispose the control whose handler is still running.
        private void OnWatchedChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EditorDocument.ViewMode))
                RebuildOptions();
        }

        private void Rebuild()
        {
            DisposeOptionAttachments();
            _switcherAttachment?.Dispose();
            _switcherAttachment = null;
            _syncAvailability = null;
            // The trailing control is the caller's and outlives every rebuild: taken out, never disposed.
            foreach (var child in Children.ToArray())
            {
                if (ReferenceEquals(child, _trailing))
                {
                    Detach(child);
                    continue;
                }
                Remove(child);
            }

            var workspace = _viewSwitch?.Documents.Active;

            // FIRST, and before the options: DockLayout consumes space in child order, so the switcher
            // has to claim its width before the filling child is handed the remainder. No document, no
            // switcher — there is no view to switch, and an empty window says so better than a greyed
            // control would, the same principle DevelopCommandRegistrar's predicate follows.
            if (_viewSwitch is { } viewSwitch && workspace is not null)
            {
                // Its own container rather than the bare SegmentedControl: a Right dock is handed the
                // band's FULL height, which would stretch a control designed at FontSize.Sm, whereas an
                // Inline centres it. The padding is the gap to the options on its left, which
                // DockLayout — unlike StackLayout — provides no spacing of its own for.
                var group = new Inline { Name = ViewSwitcherGroupName, Padding = new Padding(Tokens.SpacingLg, 0, 0, 0) };
                SetDock(group, DockPosition.Right);
                Add(group);
                _switcherAttachment = BuildViewSwitcher(group, workspace, viewSwitch, out _syncAvailability);
            }

            // Second, so it docks left of the switcher, which claimed the right edge first.
            if (_trailing is not null)
            {
                SetDock(_trailing, DockPosition.Right);
                Add(_trailing);
            }

            // Added last, so LastChildFill gives it the band minus the switcher.
            Add(BuildOptions(workspace));
        }

        private void RebuildOptions()
        {
            DisposeOptionAttachments();
            foreach (var child in Children.Where(c => c.Name == OptionsStripName).ToArray())
                Remove(child);
            // Still the last child, so LastChildFill still hands it the band minus the switcher.
            Add(BuildOptions(_viewSwitch?.Documents.Active));
        }

        private void DisposeOptionAttachments()
        {
            _optionsAttachment?.Dispose();
            _optionsAttachment = null;
            _modeAttachment?.Dispose();
            _modeAttachment = null;
        }

        private OptionsStrip BuildOptions(EditorDocument? workspace)
        {
            // The tool's own controls go into one child of this strip rather than straight into it, so
            // that the switcher can be pushed to the far end: Justify spreads CHILDREN, and with the
            // options loose in the band it would spread those apart instead.
            var options = new OptionsStrip { Gap = StripGap, Name = OptionsStripName };
            options.Padding = new Padding(Tokens.SpacingMd, 0, Tokens.SpacingMd, 0);

            // Develop has no tools: the band keeps the switcher, with Reset and Edit in Editor beside it, and
            // nothing that would act on the layers the develop view hides.
            if (workspace?.ViewMode == DocumentViewMode.Develop)
                return options;

            // A live modal gesture owns the whole band, the mode buttons included: Ctrl+T overrides
            // whatever the rail has highlighted, and a combine mode left standing there would go on
            // offering to change the very selection the transform is in the middle of moving.
            var gestureOptions = _gesture?.Options;
            var shownOptions = gestureOptions ?? _tools.Active.Options;
            // A fixed Auto-Select has nothing to offer, so the Move tool shows its chip alone.
            if (shownOptions is MoveOptionsViewModel { AutoSelectFixed: true })
                shownOptions = null;
            bool showsModes = gestureOptions is null && IsSelectionTool(_tools.Active.Id);

            // The four boolean modes come FIRST and belong to every selection tool, so they are built
            // from ToolManager.SelectionModes rather than from the active tool's own options — a
            // selection's combine mode is a property of the selection, not of whichever tool is drawing
            // it, and Photoshop carries it across a tool switch.
            if (showsModes)
            {
                _modeAttachment = BuildModeStrip(options, _tools.SelectionModes);
                if (shownOptions is not null)
                    AddSeparator(options);
            }

            _optionsAttachment = shownOptions switch
            {
                // Before the BrushOptionsViewModel arm, deliberately: CloneOptionsViewModel derives
                // from it, and a type-pattern switch takes the first arm that matches — the base arm
                // would swallow the clone stamp and its two toggles would never be built.
                CloneOptionsViewModel clone => BuildCloneStrip(options, clone),
                SpotHealOptionsViewModel heal => BuildSpotHealStrip(options, heal),
                BrushOptionsViewModel brush => BuildBrushStrip(options, brush),
                WandOptionsViewModel wand => BuildWandStrip(options, wand),
                RoundedMarqueeOptionsViewModel rounded => BuildRoundedMarqueeStrip(options, rounded),
                CropOptionsViewModel crop => BuildCropStrip(options, crop),
                MoveOptionsViewModel move => BuildMoveStrip(options, move),
                TextOptionsViewModel text => BuildTextStrip(options, text, _fonts, _returnFocus),
                TransformOptionsViewModel transform => BuildTransformStrip(options, transform),
                BucketOptionsViewModel bucket => BuildBucketStrip(options, bucket),
                GradientOptionsViewModel gradient => BuildGradientStrip(options, gradient, _editGradient),
                ShapeOptionsViewModel shapes => BuildShapesStrip(options, shapes),
                _ => null,
            };

            // The tool chip names whose options these are (v0.32, §3.2), on every rail tool's strip, so the
            // band is never blank while a tool is active. A gesture's strip names the gesture rather than the
            // rail tool, which it displaces.
            var chip = gestureOptions switch
            {
                null => BuildToolChip(_tools.Active.Id),
                TransformOptionsViewModel => BuildToolChip(IconKind.Scale3d, FreeTransformTitle),
                _ => null,
            };
            if (chip is not null)
            {
                options.Insert(0, chip);
                if (options.Children.Count > 1)
                    options.Insert(1, NewSeparator());
            }
            options.Seal();
            return options;
        }

        private static bool IsSelectionTool(ToolId id) =>
            id
                is ToolId.MarqueeRect
                    or ToolId.MarqueeRoundedRect
                    or ToolId.MarqueeEllipse
                    or ToolId.Lasso
                    or ToolId.PolygonLasso
                    or ToolId.Wand;

        /// <summary>
        /// Built and measured off-tree, never attached or shown: this exists purely to learn the height
        /// the tallest strip needs. It probes one of EVERY control kind the strips below use, because
        /// the band is pinned once and <see cref="ClipsContent"/> is true — a kind taller than the
        /// height measured from a scrub field alone would be silently cropped rather than given room.
        /// Adding a control kind to a strip means adding it here too.
        /// </summary>
        private static int MeasureStripHeight()
        {
            var probe = new Inline { Gap = StripGap };
            probe.Add(BuildToolChip(ToolId.Brush));
            AddSeparator(probe);
            probe.Add(new BrushTipPreview());
            AddScrub(probe, "Hardness", 0, 1, 0.01, 1, _ => { }, ValueFormat.PercentOfOne);
            // The returned attachment is disposed immediately: this probe is thrown away, and leaving
            // its PropertyChanged subscription behind would tie a discarded control to a live model.
            BuildModeStrip(probe, new SelectionModeState()).Dispose();
            AddCheckBox(probe, "Contiguous", false, _ => { });
            AddNumber(probe, "W", 1, _ => { }, ValueFormat.Plain);
            AddChoice(probe, "Ratio", ["Free"], 0, _ => { });
            probe.Add(new GradientSwatchButton(new GradientOptionsViewModel()));
            // The available width fed in here is irrelevant to the result: AddScrub gives its field an
            // explicit Width, so the field never consults it, and Label doesn't wrap. Passed
            // as int.MaxValue rather than some plausible-looking pixel count so nothing about this number
            // needs explaining.
            return probe.Measure(new Size(int.MaxValue, int.MaxValue)).Height;
        }
    }

    /// <summary>
    /// FR-TXT-02's eight properties, in the order a person reaches for them: what it looks like, then
    /// how big, then what colour, then how it sits on the line.
    ///
    /// <para><b>Focus is the whole difficulty of this strip.</b> The canvas must hold keyboard focus to
    /// receive <c>WM_CHAR</c>, and every control here takes focus when it is clicked — so a font chosen
    /// mid-edit would leave the next keystroke going into the font picker instead of onto the picture.
    /// Each control therefore hands focus back once its change has committed. A combo box is safe to do
    /// this from because <c>SelectionChanged</c> fires after its list has closed, so returning focus
    /// cannot fight a popup that is still open.</para>
    ///
    /// <para>The session itself survives all of this untouched: <c>CanvasControl.OnLostFocus</c> resets
    /// the input reducer's latches and nothing else — it never reaches the active tool.</para>
    /// </summary>
    private static Attachment BuildTextStrip(Inline root, TextOptionsViewModel text, IFontCatalogPort? fonts, Action? returnFocus)
    {
        // Families come from the ENGINE's DirectWrite (spec §2.1), so a name offered here is one the
        // engine will resolve the same way when it lays the text out.
        var families = fonts?.Families ?? [];
        // The three choices go without a label, as in other type bars: their values say what they are, and the
        // room is what lets Leading and Tracking fit beside the layout button. A tooltip still names each.
        var tips = new List<Tooltip>();
        if (families.Count > 0)
        {
            int current = Math.Max(0, IndexOfFamily(families, text.FontFamily));
            var font = AddChoice(
                root,
                "Font",
                families,
                current,
                index =>
                {
                    text.FontFamily = families[index];
                    returnFocus?.Invoke();
                },
                width: FontChoiceWidth,
                showLabel: false
            );
            tips.Add(new Tooltip { Target = font, Text = "Font" });
        }

        var weight = AddChoice(
            root,
            "Weight",
            [.. FontWeights.Ordered.Select(FontWeights.NameOf)],
            Math.Max(0, Array.IndexOf(FontWeights.Ordered, text.Weight)),
            index =>
            {
                text.Weight = FontWeights.Ordered[index];
                returnFocus?.Invoke();
            },
            showLabel: false
        );
        tips.Add(new Tooltip { Target = weight, Text = "Weight" });

        var style = AddChoice(
            root,
            "Style",
            [.. StyleOrder.Select(v => v.ToString())],
            Math.Max(0, Array.IndexOf(StyleOrder, text.Style)),
            index =>
            {
                text.Style = StyleOrder[index];
                returnFocus?.Invoke();
            },
            showLabel: false
        );
        tips.Add(new Tooltip { Target = style, Text = "Style" });

        AddNumber(
            root,
            "Size",
            text.SizePt,
            v =>
            {
                text.SizePt = v;
                returnFocus?.Invoke();
            },
            new ValueFormat("pt", 1),
            min: TextOptionsViewModel.MinSizePt
        );
        AddSeparator(root);

        // A swatch that opens the picker, without the wide hex field beside it (v0.32, §3.2): the hex
        // field is inside the picker. Set before the first layout.
        var color = new ColorPicker
        {
            ShowTrigger = true,
            ShowAlpha = true,
            ShowHexInput = false,
            Value = ToColor(text.Color),
        };
        color.ValueChanged += c =>
        {
            text.Color = ToRgba(c);
            returnFocus?.Invoke();
        };
        AddLabelled(root, "Color", color);
        AddSeparator(root);

        AddChoice(
            root,
            "Align",
            [.. AlignOrder.Select(v => v.ToString())],
            Math.Max(0, Array.IndexOf(AlignOrder, text.Alignment)),
            index =>
            {
                text.Alignment = AlignOrder[index];
                returnFocus?.Invoke();
            }
        );
        AddSeparator(root);

        // Zero is automatic — the font's own metrics — which is why the floor is 0 rather than 1.
        AddNumber(
            root,
            "Leading",
            text.LineHeightFactor,
            v =>
            {
                text.LineHeightFactor = v;
                returnFocus?.Invoke();
            },
            new ValueFormat("", 2),
            min: 0,
            width: EditorMetrics.TypeMetricFieldWidth
        );

        AddNumber(
            root,
            "Tracking",
            text.TrackingPerMille,
            v =>
            {
                text.TrackingPerMille = v;
                returnFocus?.Invoke();
            },
            ValueFormat.Plain,
            width: EditorMetrics.TypeMetricFieldWidth
        );

        // Nothing else to unsubscribe: every wire above runs from a control this strip owns into the
        // view-model, never the other way, and the controls go with the strip on the next rebuild.
        // Clearing Target unhooks each tip from its discarded combo and closes it if it is open.
        return new Attachment(() =>
        {
            foreach (var tip in tips)
                tip.Target = null;
        });
    }

    private static readonly Darkraise.Imaging.Text.FontStyle[] StyleOrder =
    [
        Darkraise.Imaging.Text.FontStyle.Normal,
        Darkraise.Imaging.Text.FontStyle.Italic,
        Darkraise.Imaging.Text.FontStyle.Oblique,
    ];

    private static readonly TextAlignment[] AlignOrder =
    [
        TextAlignment.Left,
        TextAlignment.Center,
        TextAlignment.Right,
        TextAlignment.Justify,
    ];

    /// <summary>
    /// Case-insensitive, because a family name that came back from a settings file may not match
    /// DirectWrite's own casing, and a picker seated at -1 shows blank where the text is really Arial.
    /// </summary>
    private static int IndexOfFamily(IReadOnlyList<string> families, string wanted)
    {
        for (int i = 0; i < families.Count; i++)
            if (string.Equals(families[i], wanted, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    private static Color ToColor(ColorRgba c) => new(c.R, c.G, c.B, c.A);

    private static ColorRgba ToRgba(Color c) => new(c.R, c.G, c.B, c.A);

    /// <summary>
    /// Every field is wired both directions through the SAME two setters that already guard against a
    /// redundant write: <see cref="NumberInput.Value"/> raises <c>ValueChanged</c> only when the value changes,
    /// and <see cref="BrushOptionsViewModel"/>'s properties go through <c>ObservableObject.Set</c>, which does
    /// the same. A drag sets the view-model, which raises <c>PropertyChanged</c>, which sets the field back to
    /// the value it is already at — that second setter is the one that stops, since nothing changed on that
    /// hop. A boolean re-entry flag would work too, but could be left stuck by an exception between set and
    /// reset; this has no such state to get stuck.
    /// </summary>
    private static Attachment BuildBrushStrip(Inline root, BrushOptionsViewModel brush)
    {
        var tip = new BrushTipPreview { TipSize = brush.Size, Hardness = TipHardness(brush) };
        root.Add(tip);
        // A pixel field rather than a scrub (v0.32, §3.2): a size is a number a person types, and its
        // range is too wide for a drag to place with any precision.
        var size = AddNumber(
            root,
            "Size",
            brush.Size,
            v => brush.Size = v,
            ValueFormat.Pixels,
            BrushOptionsViewModel.MinSize,
            BrushOptionsViewModel.MaxSize
        );
        // Absent for the pencil rather than present-and-inert: PencilApplier's thresholded tip never
        // reads TipHardness, so a field here would move and change nothing on screen.
        var hardness = brush.SupportsHardness
            ? AddScrub(root, "Hardness", 0, 1, 0.01, brush.Hardness, v => brush.Hardness = v, ValueFormat.PercentOfOne)
            : null;
        if (brush.SupportsOpacityAndFlow)
            AddSeparator(root);
        var opacity = brush.SupportsOpacityAndFlow
            ? AddScrub(root, "Opacity", 0, 1, 0.01, brush.Opacity, v => brush.Opacity = v, ValueFormat.PercentOfOne)
            : null;
        var flow = brush.SupportsOpacityAndFlow
            ? AddScrub(root, "Flow", 0, 1, 0.01, brush.Flow, v => brush.Flow = v, ValueFormat.PercentOfOne)
            : null;

        void OnBrushPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(BrushOptionsViewModel.Size):
                    size.Value = brush.Size;
                    tip.TipSize = brush.Size;
                    break;
                case nameof(BrushOptionsViewModel.Hardness):
                    if (hardness is { } hardnessField)
                        hardnessField.Value = brush.Hardness;
                    tip.Hardness = TipHardness(brush);
                    break;
                case nameof(BrushOptionsViewModel.Opacity):
                    if (opacity is { } opacityField)
                        opacityField.Value = brush.Opacity;
                    break;
                case nameof(BrushOptionsViewModel.Flow):
                    if (flow is { } flowField)
                        flowField.Value = brush.Flow;
                    break;
            }
        }

        brush.PropertyChanged += OnBrushPropertyChanged;
        return new Attachment(() => brush.PropertyChanged -= OnBrushPropertyChanged);
    }

    // The pencil's tip is thresholded and never reads hardness, so its preview is always the hard disc.
    private static double TipHardness(BrushOptionsViewModel brush) => brush.SupportsHardness ? brush.Hardness : 1.0;

    /// <summary>
    /// FR-TOOL-07's two modes, on top of the brush strip the clone stamp shares with the paint tools.
    /// The brush half is built by the very same method the brush uses, so the two cannot drift.
    /// </summary>
    private static Attachment BuildCloneStrip(Inline root, CloneOptionsViewModel clone)
    {
        var brushPart = BuildBrushStrip(root, clone);
        AddSeparator(root);
        var aligned = AddCheckBox(root, "Aligned", clone.Aligned, v => clone.Aligned = v);
        var sampleAll = AddCheckBox(root, "Sample All Layers", clone.SampleAllLayers, v => clone.SampleAllLayers = v);

        void OnClonePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(CloneOptionsViewModel.Aligned):
                    aligned.IsChecked = clone.Aligned;
                    break;
                case nameof(CloneOptionsViewModel.SampleAllLayers):
                    sampleAll.IsChecked = clone.SampleAllLayers;
                    break;
            }
        }

        clone.PropertyChanged += OnClonePropertyChanged;
        return new Attachment(() =>
        {
            clone.PropertyChanged -= OnClonePropertyChanged;
            brushPart.Dispose();
        });
    }

    /// <summary>FR-TOOL-08's Size and Hardness, from the brush strip, and its Sample All Layers.</summary>
    private static Attachment BuildSpotHealStrip(Inline root, SpotHealOptionsViewModel heal)
    {
        var brushPart = BuildBrushStrip(root, heal);
        AddSeparator(root);
        var sampleAll = AddCheckBox(root, "Sample All Layers", heal.SampleAllLayers, v => heal.SampleAllLayers = v);

        void OnHealPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SpotHealOptionsViewModel.SampleAllLayers))
                sampleAll.IsChecked = heal.SampleAllLayers;
        }

        heal.PropertyChanged += OnHealPropertyChanged;
        return new Attachment(() =>
        {
            heal.PropertyChanged -= OnHealPropertyChanged;
            brushPart.Dispose();
        });
    }

    /// <summary>
    /// FR-SEL-04's mode buttons, bound two ways to the one <see cref="SelectionModeState"/> every
    /// selection tool reads. Two-way through setters that both no-op on a redundant write —
    /// <see cref="SegmentedControl.SelectedIndex"/> and <c>ObservableObject.Set</c> — so the echo stops
    /// on the second hop, exactly as the brush fields do.
    /// </summary>
    private static Attachment BuildModeStrip(Inline root, SelectionModeState modes)
    {
        // Square icon segments (spec §5.2, R4): one IconButton per mode, so each segment is as wide as it is tall.
        var segmented = new SegmentedControl
        {
            Name = ModeGroupName,
            SizeVariant = FontSize.Sm,
            Width = ModeOrder.Length * EditorMetrics.IconButton,
            Height = EditorMetrics.IconButton,
        };
        foreach (var mode in ModeOrder)
            segmented.AddItem("", IconFor(mode), NameOf(mode));
        segmented.SelectedIndex = Array.IndexOf(ModeOrder, modes.Mode);
        segmented.SelectionChanged += index =>
        {
            if (index >= 0 && index < ModeOrder.Length)
                modes.Mode = ModeOrder[index];
        };

        void OnModesChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SelectionModeState.Mode))
                segmented.SelectedIndex = Array.IndexOf(ModeOrder, modes.Mode);
        }

        modes.PropertyChanged += OnModesChanged;
        root.Add(segmented);

        return new Attachment(() => modes.PropertyChanged -= OnModesChanged);
    }

    /// <summary>
    /// Spec §1.4's Layers|Develop switcher, at the far end of the band. Bound two ways to the ACTIVE
    /// workspace's own <see cref="EditorDocument.ViewMode"/>, the same shape
    /// <see cref="BuildModeStrip"/> uses and for the same reason: both setters no-op on a redundant
    /// write, so the echo stops on the second hop.
    ///
    /// <para>A click runs the command rather than assigning the property. The menu row, a future chord
    /// and this segment are then three ways into one handler instead of two behaviours to keep in
    /// step — and the dispatcher's own predicate stays the single authority on whether the switch is
    /// allowed at all.</para>
    ///
    /// <para><see cref="SegmentedControl.SelectedIndex"/> raises
    /// <see cref="SegmentedControl.SelectionChanged"/> on any change, its first one included, so the
    /// initial index is written BEFORE the handler is attached — otherwise merely building the strip
    /// would dispatch a command.</para>
    /// </summary>
    /// <summary>Re-reads whether the switcher and Develop's two buttons may be pressed; the workspace calls it on every availability change.</summary>
    public static void RefreshAvailability(ToolOptionsBar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        (bar.Root as Root)?.SyncAvailability();
    }

    private static Attachment BuildViewSwitcher(
        Inline root,
        EditorDocument workspace,
        DocumentViewSwitch viewSwitch,
        out Action syncAvailability
    )
    {
        var segmented = new SegmentedControl { SizeVariant = FontSize.Sm };
        foreach (var mode in ViewModeOrder)
            segmented.AddItem(NameOf(mode), IconFor(mode));
        segmented.SelectedIndex = Array.IndexOf(ViewModeOrder, workspace.ViewMode);
        segmented.SelectionChanged += index =>
        {
            if (index >= 0 && index < ViewModeOrder.Length)
                viewSwitch.Invoke(CommandFor(ViewModeOrder[index]));
        };

        // Develop's two actions sit beside the switch (v0.32, D82), where doc 12 puts them, instead of at
        // the foot of a panel that scrolls. Through the dispatcher like the switch itself, so the menu row
        // and the button cannot disagree about when either is allowed.
        var reset = new Button
        {
            Text = DevelopResetText,
            Command = new RelayCommand(() => viewSwitch.Invoke(CommandId.ResetDevelop)),
        };
        var commit = new Button
        {
            Text = DevelopCommitText,
            Variant = ButtonVariant.Primary,
            Command = new RelayCommand(() => viewSwitch.Invoke(CommandId.CommitDevelop)),
        };
        EditorTooltips.Command(reset, CommandId.ResetDevelop, DevelopResetText);
        EditorTooltips.Command(commit, CommandId.CommitDevelop, DevelopCommitText);

        // Develop's compare layout (spec §5.2, §6.5): the edit alone, a split, or two panes. Written straight to the
        // document because the layout is the document's own display state; no command stands behind it.
        var compare = new SegmentedControl { Name = CompareViewName, SizeVariant = FontSize.Sm };
        foreach (var view in CompareViewOrder)
            compare.AddItem("", IconFor(view), NameOf(view));
        compare.SelectedIndex = Array.IndexOf(CompareViewOrder, workspace.CompareView);
        compare.SelectionChanged += index =>
        {
            if (index >= 0 && index < CompareViewOrder.Length)
                workspace.CompareView = CompareViewOrder[index];
        };

        // Spec §5.2's clipping overlay toggle, the strip's way to the state O and the histogram triangles flip. Written
        // straight to the document like the compare layout: DevelopSessionCoordinator carries the flag to the canvas.
        var overlay = new Toggle
        {
            Name = ClippingOverlayToggleName,
            Icon = IconKind.TriangleAlert,
            IconSize = EditorMetrics.Glyph,
            Width = EditorMetrics.IconButton,
            Height = EditorMetrics.IconButton,
            IsOn = workspace.ClippingOverlay,
        };
        overlay.IsOnChanged += on => workspace.ClippingOverlay = on;
        EditorTooltips.Command(overlay, CommandId.ToggleClippingOverlay, ClippingOverlayText);

        void ShowDevelopActions()
        {
            bool developing = workspace.ViewMode == DocumentViewMode.Develop;
            overlay.Visible = developing;
            compare.Visible = developing;
            reset.Visible = developing;
            commit.Visible = developing;
        }

        void OnWorkspaceChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(EditorDocument.ClippingOverlay))
            {
                overlay.IsOn = workspace.ClippingOverlay;
                return;
            }
            if (e.PropertyName == nameof(EditorDocument.CompareView))
            {
                compare.SelectedIndex = Array.IndexOf(CompareViewOrder, workspace.CompareView);
                return;
            }
            if (e.PropertyName != nameof(EditorDocument.ViewMode))
                return;
            segmented.SelectedIndex = Array.IndexOf(ViewModeOrder, workspace.ViewMode);
            ShowDevelopActions();
            SyncAvailability();
        }

        // The switch and the two buttons grey with the commands they run. The segment is put back on
        // the document's own view too, so a leave that was cancelled does not leave it showing Edit.
        void SyncAvailability()
        {
            segmented.SelectedIndex = Array.IndexOf(ViewModeOrder, workspace.ViewMode);
            if (viewSwitch.CanInvoke is not { } canInvoke)
                return;
            segmented.Enabled = canInvoke(
                workspace.ViewMode == DocumentViewMode.Develop ? CommandId.ExitDevelop : CommandId.EnterDevelop
            );
            reset.Enabled = canInvoke(CommandId.ResetDevelop);
            commit.Enabled = canInvoke(CommandId.CommitDevelop);
        }
        syncAvailability = SyncAvailability;

        ShowDevelopActions();
        SyncAvailability();
        workspace.PropertyChanged += OnWorkspaceChanged;
        root.Add(overlay);
        root.Add(compare);
        root.Add(reset);
        root.Add(commit);
        root.Add(segmented);

        return new Attachment(() => workspace.PropertyChanged -= OnWorkspaceChanged);
    }

    /// <summary>
    /// The name on the container the switcher sits in. Named rather than found by type: the band can
    /// carry a second <see cref="SegmentedControl"/> (a selection tool's combine modes), and the layout
    /// guard has to assert on the switcher's own docked slot, not on whichever segment it met first.
    /// </summary>
    internal const string ViewSwitcherGroupName = "viewSwitcher";

    /// <summary>The Develop compare layout's segmented group, named so a test can tell it from the view switch.</summary>
    internal const string CompareViewName = "compareView";

    internal const string ClippingOverlayToggleName = "clippingOverlay";

    internal const string ClippingOverlayText = "Clipping Overlay";

    private static readonly DevelopCompareView[] CompareViewOrder =
    [
        DevelopCompareView.Single,
        DevelopCompareView.Split,
        DevelopCompareView.SideBySide,
    ];

    private static string NameOf(DevelopCompareView view) =>
        view switch
        {
            DevelopCompareView.Single => "Single view",
            DevelopCompareView.Split => "Split before and after",
            DevelopCompareView.SideBySide => "Before and after side by side",
            _ => view.ToString(),
        };

    private static IconKind IconFor(DevelopCompareView view) =>
        view switch
        {
            DevelopCompareView.Split => IconKind.SquareSplitHorizontal,
            DevelopCompareView.SideBySide => IconKind.Columns2,
            _ => IconKind.Square,
        };

    /// <summary>The selection combine modes' segmented group, named so a test can tell it from the view switch.</summary>
    internal const string ModeGroupName = "opt:Mode";

    internal const string OptionsStripName = "options-strip";

    internal const string DevelopResetText = "Reset";
    internal const string DevelopCommitText = "Edit in Editor";

    private static readonly DocumentViewMode[] ViewModeOrder = [DocumentViewMode.Layers, DocumentViewMode.Develop];

    private static string NameOf(DocumentViewMode mode) =>
        mode switch
        {
            DocumentViewMode.Layers => "Edit",
            DocumentViewMode.Develop => "Develop",
            _ => mode.ToString(),
        };

    private static IconKind IconFor(DocumentViewMode mode) =>
        mode == DocumentViewMode.Develop ? IconKind.Aperture : IconKind.Layers;

    private static CommandId CommandFor(DocumentViewMode mode) =>
        mode == DocumentViewMode.Develop ? CommandId.EnterDevelop : CommandId.ExitDevelop;

    private static readonly SelectionCombineMode[] ModeOrder =
    [
        SelectionCombineMode.Replace,
        SelectionCombineMode.Add,
        SelectionCombineMode.Subtract,
        SelectionCombineMode.Intersect,
    ];

    private static string NameOf(SelectionCombineMode mode) =>
        mode switch
        {
            SelectionCombineMode.Replace => "New selection",
            SelectionCombineMode.Add => "Add to selection",
            SelectionCombineMode.Subtract => "Subtract from selection",
            SelectionCombineMode.Intersect => "Intersect with selection",
            _ => mode.ToString(),
        };

    private static IconKind IconFor(SelectionCombineMode mode) =>
        mode switch
        {
            SelectionCombineMode.Add => IconKind.SquaresUnite,
            SelectionCombineMode.Subtract => IconKind.SquaresSubtract,
            SelectionCombineMode.Intersect => IconKind.SquaresIntersect,
            _ => IconKind.Square,
        };

    /// <summary>FR-SEL-03's three parameters, bound the same two ways the brush fields are.</summary>
    private static Attachment BuildWandStrip(Inline root, WandOptionsViewModel wand)
    {
        var tolerance = AddScrub(
            root,
            "Tolerance",
            WandOptionsViewModel.MinTolerance,
            WandOptionsViewModel.MaxTolerance,
            1,
            wand.Tolerance,
            v => wand.Tolerance = (int)Math.Round(v),
            ValueFormat.Plain
        );
        var contiguous = AddCheckBox(root, "Contiguous", wand.Contiguous, v => wand.Contiguous = v);
        var sampleAll = AddCheckBox(root, "Sample All Layers", wand.SampleAllLayers, v => wand.SampleAllLayers = v);

        void OnWandPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(WandOptionsViewModel.Tolerance):
                    tolerance.Value = wand.Tolerance;
                    break;
                case nameof(WandOptionsViewModel.Contiguous):
                    contiguous.IsChecked = wand.Contiguous;
                    break;
                case nameof(WandOptionsViewModel.SampleAllLayers):
                    sampleAll.IsChecked = wand.SampleAllLayers;
                    break;
            }
        }

        wand.PropertyChanged += OnWandPropertyChanged;
        return new Attachment(() => wand.PropertyChanged -= OnWandPropertyChanged);
    }

    /// <summary>The corner radius, in the same pixel field the Shapes tool uses for its own.</summary>
    private static Attachment BuildRoundedMarqueeStrip(Inline root, RoundedMarqueeOptionsViewModel rounded)
    {
        var radius = AddNumber(
            root,
            "Radius",
            rounded.Radius,
            v => rounded.Radius = v,
            ValueFormat.Pixels,
            RoundedMarqueeOptionsViewModel.MinRadius,
            RoundedMarqueeOptionsViewModel.MaxRadius
        );

        void OnRoundedPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(RoundedMarqueeOptionsViewModel.Radius))
                radius.Value = rounded.Radius;
        }

        rounded.PropertyChanged += OnRoundedPropertyChanged;
        return new Attachment(() => rounded.PropertyChanged -= OnRoundedPropertyChanged);
    }

    /// <summary>
    /// The paint bucket's strip. Nearly the wand's, because the bucket's region IS the wand's — the
    /// differences are an anti-alias toggle and an opacity, neither of which a selection has a use for.
    /// </summary>
    private static Attachment BuildBucketStrip(Inline root, BucketOptionsViewModel bucket)
    {
        var tolerance = AddScrub(
            root,
            "Tolerance",
            BucketOptionsViewModel.MinTolerance,
            BucketOptionsViewModel.MaxTolerance,
            1,
            bucket.Tolerance,
            v => bucket.Tolerance = (int)Math.Round(v),
            ValueFormat.Plain
        );
        var opacity = AddScrub(
            root,
            "Opacity",
            0,
            100,
            1,
            bucket.Opacity * 100,
            v => bucket.Opacity = v / 100.0,
            ValueFormat.Percent
        );
        AddSeparator(root);
        var contiguous = AddCheckBox(root, "Contiguous", bucket.Contiguous, v => bucket.Contiguous = v);
        var antiAlias = AddCheckBox(root, "Anti-alias", bucket.AntiAlias, v => bucket.AntiAlias = v);
        var sampleAll = AddCheckBox(root, "Sample All Layers", bucket.SampleAllLayers, v => bucket.SampleAllLayers = v);

        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(BucketOptionsViewModel.Tolerance):
                    tolerance.Value = bucket.Tolerance;
                    break;
                case nameof(BucketOptionsViewModel.Opacity):
                    opacity.Value = bucket.Opacity * 100;
                    break;
                case nameof(BucketOptionsViewModel.Contiguous):
                    contiguous.IsChecked = bucket.Contiguous;
                    break;
                case nameof(BucketOptionsViewModel.AntiAlias):
                    antiAlias.IsChecked = bucket.AntiAlias;
                    break;
                case nameof(BucketOptionsViewModel.SampleAllLayers):
                    sampleAll.IsChecked = bucket.SampleAllLayers;
                    break;
            }
        }

        bucket.PropertyChanged += OnChanged;
        return new Attachment(() => bucket.PropertyChanged -= OnChanged);
    }

    private static readonly ShapeKind[] ShapeKindOrder = [ShapeKind.Rectangle, ShapeKind.Ellipse, ShapeKind.Line];

    /// <summary>
    /// FR-TXT-07's options, bound the same two ways the brush fields are. The corner radius shows only for a
    /// rectangle, the one kind it changes, and its divider goes with it so Ellipse and Line do not end on one.
    /// </summary>
    private static Attachment BuildShapesStrip(Inline root, ShapeOptionsViewModel shapes)
    {
        var kind = new SegmentedControl { SizeVariant = FontSize.Sm };
        foreach (var value in ShapeKindOrder)
            kind.AddItem(value.ToString());
        kind.SelectedIndex = Array.IndexOf(ShapeKindOrder, shapes.Kind);
        kind.SelectionChanged += index =>
        {
            if (index >= 0 && index < ShapeKindOrder.Length)
                shapes.Kind = ShapeKindOrder[index];
        };
        AddLabelled(root, "Shape", kind);
        AddSeparator(root);

        var (hasFill, fill) = AddSwitchedColor(
            root,
            "Fill",
            shapes.HasFill,
            shapes.Fill,
            v => shapes.HasFill = v,
            c => shapes.Fill = c
        );
        var (hasStroke, stroke) = AddSwitchedColor(
            root,
            "Stroke",
            shapes.HasStroke,
            shapes.Stroke,
            v => shapes.HasStroke = v,
            c => shapes.Stroke = c
        );
        var strokeWidth = AddNumber(
            root,
            "Stroke width",
            shapes.StrokeWidth,
            v => shapes.StrokeWidth = v,
            new ValueFormat("px", 1),
            ShapeOptionsViewModel.MinStrokeWidth,
            ShapeOptionsViewModel.MaxStrokeWidth
        );

        var radiusDivider = NewSeparator();
        root.Add(radiusDivider);
        var radius = AddNumber(
            root,
            "Corner radius",
            shapes.CornerRadius,
            v => shapes.CornerRadius = v,
            ValueFormat.Pixels,
            0,
            ShapeOptionsViewModel.MaxCornerRadius
        );
        var radiusGroup = radius.Parent!;
        void ShowRadius()
        {
            radiusDivider.Visible = shapes.SupportsCornerRadius;
            radiusGroup.Visible = shapes.SupportsCornerRadius;
        }
        ShowRadius();

        void OnShapesPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(ShapeOptionsViewModel.Kind):
                    kind.SelectedIndex = Array.IndexOf(ShapeKindOrder, shapes.Kind);
                    ShowRadius();
                    break;
                case nameof(ShapeOptionsViewModel.HasFill):
                    hasFill.IsChecked = shapes.HasFill;
                    break;
                case nameof(ShapeOptionsViewModel.Fill):
                    fill.Value = ToColor(shapes.Fill);
                    break;
                case nameof(ShapeOptionsViewModel.HasStroke):
                    hasStroke.IsChecked = shapes.HasStroke;
                    break;
                case nameof(ShapeOptionsViewModel.Stroke):
                    stroke.Value = ToColor(shapes.Stroke);
                    break;
                case nameof(ShapeOptionsViewModel.StrokeWidth):
                    strokeWidth.Value = shapes.StrokeWidth;
                    break;
                case nameof(ShapeOptionsViewModel.CornerRadius):
                    radius.Value = shapes.CornerRadius;
                    break;
            }
        }

        shapes.PropertyChanged += OnShapesPropertyChanged;
        return new Attachment(() => shapes.PropertyChanged -= OnShapesPropertyChanged);
    }

    /// <summary>
    /// A colour that can be switched off: the check box says whether it is used, the swatch beside it picks it.
    /// "No fill" is a real answer a color alone cannot express (<see cref="ShapeOptionsViewModel"/>'s remarks).
    /// </summary>
    private static (CheckBox Toggle, ColorPicker Picker) AddSwitchedColor(
        Inline root,
        string label,
        bool on,
        ColorRgba initial,
        Action<bool> onToggled,
        Action<ColorRgba> onPicked
    )
    {
        var toggle = new CheckBox { Text = label, IsChecked = on };
        toggle.CheckedChanged += onToggled;
        var picker = new ColorPicker
        {
            ShowTrigger = true,
            ShowAlpha = true,
            ShowHexInput = false,
            Value = ToColor(initial),
            Disabled = !on,
        };
        toggle.CheckedChanged += v => picker.Disabled = !v;
        picker.ValueChanged += c => onPicked(ToRgba(c));
        var group = new Inline { Gap = GroupGap, Name = "opt:" + label };
        group.Add(toggle);
        group.Add(picker);
        root.Add(group);
        return (toggle, picker);
    }

    private static readonly GradientShape[] ShapeOrder = [GradientShape.Linear, GradientShape.Radial];

    /// <summary>
    /// The gradient's strip, including the button that opens the stop editor — the ONLY way in, so a
    /// null callback leaves the button out rather than showing one that does nothing.
    /// </summary>
    private static Attachment BuildGradientStrip(
        Inline root,
        GradientOptionsViewModel gradient,
        Action<GradientOptionsViewModel>? editGradient
    )
    {
        GradientSwatchButton? swatch = null;
        Tooltip? swatchTip = null;
        if (editGradient is not null)
        {
            swatch = new GradientSwatchButton(gradient);
            swatch.Click += () => editGradient(gradient);
            swatchTip = new Tooltip { Target = swatch, Text = "Edit gradient" };
            AddLabelled(root, "Stops", swatch);
        }

        var shape = AddChoice(
            root,
            "Style",
            [.. ShapeOrder.Select(v => v.ToString())],
            Array.IndexOf(ShapeOrder, gradient.Shape),
            i => gradient.Shape = ShapeOrder[Math.Clamp(i, 0, ShapeOrder.Length - 1)]
        );
        AddSeparator(root);
        var opacity = AddScrub(
            root,
            "Opacity",
            0,
            100,
            1,
            gradient.Opacity * 100,
            v => gradient.Opacity = v / 100.0,
            ValueFormat.Percent
        );
        AddSeparator(root);
        var reverse = AddCheckBox(root, "Reverse", gradient.Reverse, v => gradient.Reverse = v);
        var dither = AddCheckBox(root, "Dither", gradient.Dither, v => gradient.Dither = v);

        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(GradientOptionsViewModel.Shape):
                    shape.SelectedIndex = Array.IndexOf(ShapeOrder, gradient.Shape);
                    break;
                case nameof(GradientOptionsViewModel.Opacity):
                    opacity.Value = gradient.Opacity * 100;
                    break;
                case nameof(GradientOptionsViewModel.Reverse):
                    reverse.IsChecked = gradient.Reverse;
                    swatch?.Invalidate();
                    break;
                case nameof(GradientOptionsViewModel.Dither):
                    dither.IsChecked = gradient.Dither;
                    break;
                case nameof(GradientOptionsViewModel.Authored):
                    swatch?.Invalidate();
                    break;
            }
        }

        gradient.PropertyChanged += OnChanged;
        return new Attachment(() =>
        {
            gradient.PropertyChanged -= OnChanged;
            // Clearing Target unhooks the tip from the discarded swatch and closes it if it is open.
            if (swatchTip is not null)
                swatchTip.Target = null;
        });
    }

    /// <summary>
    /// The crop tool's aspect preset, its custom ratio, Swap and its two mode toggles (doc 12 §Options bar), bound the
    /// same two ways the brush fields are. The preset list is <see cref="CropAspects.Order"/>, the one Develop's crop
    /// shows (D140). The custom width and height show only under Custom: at any other preset they would read as a
    /// ratio in force.
    /// </summary>
    private static Attachment BuildCropStrip(Inline root, CropOptionsViewModel crop)
    {
        var preset = AddChoice(
            root,
            "Ratio",
            [.. CropAspects.Order.Select(CropAspects.Label)],
            CropAspects.Order.IndexOf(crop.Preset),
            index => crop.Preset = CropAspects.Order[index]
        );
        // Floored here: RatioFor answers null for a zero or negative ratio, which degrades Custom to Free.
        var width = AddNumber(root, "W", crop.CustomWidth, v => crop.CustomWidth = v, new ValueFormat("", 2), min: 1);
        var height = AddNumber(root, "H", crop.CustomHeight, v => crop.CustomHeight = v, new ValueFormat("", 2), min: 1);
        var swap = new Button { Name = "Swap", Text = "Swap" };
        swap.Click += () => crop.Portrait = !crop.Portrait;
        root.Add(swap);

        void SyncCustomFields()
        {
            bool custom = crop.Preset == AspectPreset.Custom;
            width.Parent!.Visible = custom;
            height.Parent!.Visible = custom;
        }
        SyncCustomFields();

        AddSeparator(root);
        var straighten = AddCheckBox(root, "Straighten", crop.StraightenMode, v => crop.StraightenMode = v);
        // The whole of the owner's non-destructive-by-default ruling's escape hatch: cropping keeps the
        // pixels outside the frame unless this is ticked, and nothing else in the UI turns it on.
        var deletePixels = AddCheckBox(
            root,
            "Delete Cropped Pixels",
            crop.DeleteCroppedPixels,
            v => crop.DeleteCroppedPixels = v
        );

        void OnCropPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(CropOptionsViewModel.Preset):
                    preset.SelectedIndex = CropAspects.Order.IndexOf(crop.Preset);
                    SyncCustomFields();
                    break;
                case nameof(CropOptionsViewModel.CustomWidth):
                    width.Value = crop.CustomWidth;
                    break;
                case nameof(CropOptionsViewModel.CustomHeight):
                    height.Value = crop.CustomHeight;
                    break;
                case nameof(CropOptionsViewModel.StraightenMode):
                    straighten.IsChecked = crop.StraightenMode;
                    break;
                case nameof(CropOptionsViewModel.DeleteCroppedPixels):
                    deletePixels.IsChecked = crop.DeleteCroppedPixels;
                    break;
            }
        }

        crop.PropertyChanged += OnCropPropertyChanged;
        return new Attachment(() => crop.PropertyChanged -= OnCropPropertyChanged);
    }

    /// <summary>FR-XFRM-09's auto-select-topmost toggle, bound the same two ways.</summary>
    private static Attachment BuildMoveStrip(Inline root, MoveOptionsViewModel move)
    {
        var autoSelect = AddCheckBox(root, "Auto-Select", move.AutoSelect, v => move.AutoSelect = v);

        void OnMovePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MoveOptionsViewModel.AutoSelect))
                autoSelect.IsChecked = move.AutoSelect;
        }

        move.PropertyChanged += OnMovePropertyChanged;
        return new Attachment(() => move.PropertyChanged -= OnMovePropertyChanged);
    }

    /// <summary>
    /// FR-XFRM-05's seven numbers. No <c>Min</c> or <c>Max</c> is set on any field: the view-model
    /// clamps extents and skews itself and raises the clamped value straight back here, whereas a bound
    /// on the control would clamp FIRST and then report its own number as though a person had typed it —
    /// and the extents in particular must stay free to go negative, which is how a flip is expressed.
    /// </summary>
    private static Attachment BuildTransformStrip(Inline root, TransformOptionsViewModel transform)
    {
        // Two decimals shown, full precision kept: a field only commits when its text stops reading as
        // the current value (ValueField), so tabbing through never writes the rounding back (D73).
        var position = new ValueFormat("", 2);
        var degrees = new ValueFormat("°", 2);
        var x = AddNumber(root, "X", transform.X, v => transform.X = v, position, width: TransformFieldWidth);
        var y = AddNumber(root, "Y", transform.Y, v => transform.Y = v, position, width: TransformFieldWidth);
        AddSeparator(root);
        var width = AddNumber(root, "W", transform.Width, v => transform.Width = v, position, width: TransformFieldWidth);
        var height = AddNumber(root, "H", transform.Height, v => transform.Height = v, position, width: TransformFieldWidth);
        AddSeparator(root);
        var angle = AddNumber(
            root,
            "Angle",
            transform.AngleDegrees,
            v => transform.AngleDegrees = v,
            degrees,
            width: TransformFieldWidth
        );
        var skewX = AddNumber(
            root,
            "Skew X",
            transform.SkewXDegrees,
            v => transform.SkewXDegrees = v,
            degrees,
            width: TransformFieldWidth
        );
        var skewY = AddNumber(
            root,
            "Skew Y",
            transform.SkewYDegrees,
            v => transform.SkewYDegrees = v,
            degrees,
            width: TransformFieldWidth
        );
        ValueField[] fields = [x, y, width, height, angle, skewX, skewY];
        void ApplyEnabled()
        {
            foreach (var field in fields)
                field.Enabled = transform.IsNumericEntryEnabled;
        }
        ApplyEnabled();

        void OnTransformPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(TransformOptionsViewModel.X):
                    x.Value = transform.X;
                    break;
                case nameof(TransformOptionsViewModel.Y):
                    y.Value = transform.Y;
                    break;
                case nameof(TransformOptionsViewModel.Width):
                    width.Value = transform.Width;
                    break;
                case nameof(TransformOptionsViewModel.Height):
                    height.Value = transform.Height;
                    break;
                case nameof(TransformOptionsViewModel.AngleDegrees):
                    angle.Value = transform.AngleDegrees;
                    break;
                case nameof(TransformOptionsViewModel.SkewXDegrees):
                    skewX.Value = transform.SkewXDegrees;
                    break;
                case nameof(TransformOptionsViewModel.SkewYDegrees):
                    skewY.Value = transform.SkewYDegrees;
                    break;
                case nameof(TransformOptionsViewModel.IsNumericEntryEnabled):
                    ApplyEnabled();
                    break;
            }
        }

        transform.PropertyChanged += OnTransformPropertyChanged;
        return new Attachment(() => transform.PropertyChanged -= OnTransformPropertyChanged);
    }

    private static CheckBox AddCheckBox(Inline root, string label, bool initial, Action<bool> onChanged)
    {
        var box = new CheckBox { Text = label, IsChecked = initial };
        box.CheckedChanged += onChanged;
        root.Add(box);
        return box;
    }

    /// <summary>
    /// A labelled numeric field. <paramref name="onChanged"/> is wired AFTER the initial value is set,
    /// so building a strip cannot look like an edit; from then on the two-way echo stops on the second
    /// hop exactly as the scrub fields' does, since <see cref="NumberInput.Value"/> raises nothing when the
    /// incoming value already equals its own.
    ///
    /// <para>
    /// <paramref name="min"/> is assigned before <paramref name="initial"/>, because
    /// <see cref="NumberInput.Value"/> clamps against whatever bound is in place at the moment it is
    /// written and would otherwise seat an out-of-range starting value the control then refuses to
    /// return to.
    /// </para>
    /// </summary>
    private static ValueField AddNumber(
        Inline root,
        string label,
        double initial,
        Action<double> onChanged,
        ValueFormat format,
        double? min = null,
        double? max = null,
        int width = StripFieldWidth
    )
    {
        var input = new ValueField(format)
        {
            Width = width,
            Min = min,
            Max = max,
            Value = initial,
        };
        input.ValueChanged += onChanged;
        AddLabelled(root, label, input);
        return input;
    }

    /// <inheritdoc cref="AddNumber"/>
    private static ComboBox AddChoice(
        Inline root,
        string label,
        IReadOnlyList<string> items,
        int initial,
        Action<int> onChanged,
        int width = StripChoiceWidth,
        bool showLabel = true
    )
    {
        var combo = new ComboBox { Width = width };
        combo.Items.AddRange(items);
        combo.SelectedIndex = initial;
        combo.SelectionChanged += index =>
        {
            if (index >= 0 && index < items.Count)
                onChanged(index);
        };
        AddLabelled(root, label, combo, showLabel);
        return combo;
    }

    internal const string ToolChipName = "toolChip";

    // The narrowest field that shows "24.0 pt" whole, and the narrowest combo that shows "Semibold". With the
    // tighter gaps below they let the widest strips, Type and Clone Stamp, fit beside the switcher in a
    // 1,196 px band; a narrower band still crops.
    private const int StripFieldWidth = 56;
    private const int StripChoiceWidth = 92;

    // The narrowest combo that shows "Segoe UI" whole.
    private const int FontChoiceWidth = 104;
    private const StackGap StripGap = StackGap.Sm;
    private const StackGap GroupGap = StackGap.Xs;

    private const int TransformFieldWidth = 84;

    private const int SeparatorHeight = 18;

    private const string FreeTransformTitle = "Free Transform";

    private static Inline BuildToolChip(ToolId id) => BuildToolChip(ToolRailView.IconFor(id), ToolRailView.ToolNameFor(id));

    private static Inline BuildToolChip(IconKind icon, string title)
    {
        var chip = new Inline { Gap = StackGap.Xs, Name = ToolChipName };
        chip.Add(new Icon { Kind = icon, IconSize = 16 });
        chip.Add(new Label { Text = title, FontWeight = ThemeManager.Current.FontWeightBold });
        return chip;
    }

    private static void AddSeparator(Inline root) => root.Add(NewSeparator());

    private static Divider NewSeparator() => new() { Orientation = Orientation.Vertical, Height = SeparatorHeight };

    /// <summary>The label to the LEFT of its control, on one row (v0.32, D72): the mockups' <c>.opt-group</c>.</summary>
    private static void AddLabelled(Inline root, string label, Control control, bool showLabel = true)
    {
        var group = new Inline { Gap = GroupGap, Name = "opt:" + label };
        if (showLabel)
            group.Add(
                new Label
                {
                    Text = label,
                    FontSizeKind = FontSize.Sm,
                    TextColor = ThemeColor.Muted,
                }
            );
        group.Add(control);
        root.Add(group);
    }

    /// <summary>
    /// One scrub field where a slider and a value field used to be (spec §5.2): label inside, value as a fill,
    /// drag to scrub, click to type. Bound the same two ways the old pair was: <see cref="NumberInput.Value"/>
    /// raises nothing on an unchanged write, so the echo stops on the second hop. An Escaped scrub needs no
    /// wiring of its own: the field restores its value and raises <see cref="NumberInput.ValueChanged"/>.
    /// </summary>
    private static ScrubField AddScrub(
        Inline root,
        string label,
        double min,
        double max,
        double step,
        double initial,
        Action<double> onChanged,
        ValueFormat format
    )
    {
        var field = new ScrubField
        {
            Name = "opt:" + label,
            Label = label,
            Size = ScrubFieldSize.Sm,
            Width = EditorMetrics.OptionScrubWidth,
            Step1 = step,
            Min = min,
            Max = max,
            Format = format.Format,
            Value = initial,
            SubmitConsumesEnter = true,
        };
        // Text that still reads as the current value commits nothing, so a rounded display never writes its
        // rounding back (ValueField's rule).
        field.Parse = text => text.Trim() == format.Format(field.Value) ? field.Value : format.Parse(text);
        field.ValueChanged += onChanged;
        field.ScrubCompleted += (_, _) => CanvasFocus.ReturnFrom(field);
        field.Submitted += () => CanvasFocus.ReturnFrom(field);
        field.Cancelled += () => CanvasFocus.ReturnFrom(field);
        root.Add(field);
        return field;
    }

    internal static int ScrubFieldCountForTest(ToolOptionsBar bar) => ControlsForTest<ScrubField>(bar).Count;

    internal static void SetSizeForTest(ToolOptionsBar bar, double value) => ControlsForTest<ValueField>(bar)[0].Value = value;

    internal static double SizeForTest(ToolOptionsBar bar) => ControlsForTest<ValueField>(bar)[0].Value;

    /// <summary>Every control of one kind in the strip, in the order the strip added them.</summary>
    internal static void ReflowForTest(ToolOptionsBar bar) => StripOf(bar).Reflow();

    internal static IReadOnlyList<Control> OverflowedForTest(ToolOptionsBar bar) => StripOf(bar).Overflowed;

    private static OptionsStrip StripOf(ToolOptionsBar bar) =>
        (OptionsStrip)bar.Root.Children.Single(c => c.Name == OptionsStripName);

    internal static IReadOnlyList<T> ControlsForTest<T>(ToolOptionsBar bar)
        where T : Control => [.. Descendants<T>(bar.Root)];

    private static IEnumerable<T> Descendants<T>(Control control)
        where T : Control
    {
        if (control is T match)
            yield return match;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var found in Descendants<T>(child))
                yield return found;
    }

    private sealed class Attachment(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}
