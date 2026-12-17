using System.Collections.Immutable;
using System.ComponentModel;
using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

/// <summary>How much chrome surrounds the canvas (spec §5.3). F steps through them in this order.</summary>
public enum EditorScreenMode
{
    /// <summary>The rail, the options strip and the panel column.</summary>
    Standard,

    /// <summary>The panel column folded into a strip of panel icons.</summary>
    PanelsAsIcons,

    /// <summary>The canvas alone: rail, options strip and panels hidden.</summary>
    CanvasOnly,
}

/// <summary>
/// The editor's view half (editor spec D-ED1, §9.3, §10.2): the canvas and rulers, the tool rail and options
/// bar, the panel pane, the tools and gestures, and the commands that read them. It is a component, not a
/// control: <see cref="CreateView"/> composes the parts for a host that docks nothing itself, with the canvas inside
/// <see cref="CanvasHost"/> under its floating chrome. A host that docks the parts beside its own chrome docks
/// <see cref="Canvas"/> (or <see cref="CanvasHost"/>), the rulers, <see cref="Rail"/>, <see cref="Options"/>,
/// <see cref="Panels"/> and <see cref="IconStrip"/> itself, because GuiVerify samples the canvas through its bounds
/// as a direct child of the window. The host decides which document is active and sets <see cref="ActiveDocument"/>.
/// </summary>
public sealed class ImageEditorWorkspace : IDisposable
{
    private readonly Func<EditorDocument?> _activeDocument;
    private readonly Func<LayersPanelViewModel?> _layersModel;
    private readonly Func<LayerId?> _targetLayer;
    private readonly Func<PropertiesPanelViewModel?> _propertiesModel;
    private readonly IDisposable _adjustmentsPanelAttachment;
    private readonly Action<EditorDocument?> _showActiveDocument;
    private readonly Action _refreshAvailability;
    private readonly Func<EditorDocument?, DocumentHold> _hold;

    private const string OutsideDevelopReason = "outside Develop";
    private const string NothingToUndoInDevelop = "Nothing to undo in Develop.";
    private const string NothingToRedoInDevelop = "Nothing to redo in Develop.";
    private readonly Func<CommandId, bool> _isChecked;
    private readonly Func<CommandId, string?> _commandLabel;
    private readonly Func<bool> _isTextInputActive;
    private readonly FreeTransformController? _freeTransform;
    private readonly InpaintRunner? _inpaints;
    private readonly QuickMaskToggle? _quickMask;
    private readonly Action _teardown;
    private readonly Action<string> _applyLayout;
    private readonly Action _samplePaneWidth;
    private readonly DevelopCommandRegistrar? _developCommands;
    private readonly DevelopSessionCoordinator? _developSessions;
    private readonly ContextBar _contextBar;
    private readonly SliceSelectionState _sliceSelection = new();
    private ContainerControl? _view;
    private OperationProgressStatusCell? _statusProgress;
    private EditorScreenMode _screenMode;
    private bool _panelsHidden;

    /// <summary>
    /// A workspace over <paramref name="documents"/>: every registrar, coordinator, tool context and shortcut
    /// scope of this workspace reads that list's active document and no other (spec §3.3, D-MA9).
    /// </summary>
    public ImageEditorWorkspace(ImageEditorSession session, IEditorDocuments documents)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(documents);
        var undo = new Stack<Action>();
        try
        {
            Documents = documents;
            Session = session;
            var host = session.Host;
            var operations = session.Operations;
            var postToUi = host.Post;
            var features = session.Features;
            bool showDevelop = features.HasFlag(EditorFeatures.Develop);

            var canvas = new CanvasControl(postToUi);
            var editorStatus = new EditorStatus(postToUi);

            // Assigned below, once the reasons it reports exist; until then a refusal says nothing (v0.32, D75).
            Action<CommandId>? reportUnavailable = null;

            // Without an onError, CommandDispatcher.InvokeAsync catches a faulting handler and DISCARDS it
            // (the shortcut path throws the returned Task away), so a command that fails reports nothing at
            // all: the person presses the key and gets silence, which reads as "it worked". Refusals a
            // handler can predict are still reported by that handler, on the status bar; this is the
            // backstop for the ones it cannot, and it uses the same Error dialog as every other unexpected
            // failure in the host's window.
            // Assigned once the transform, the develop sessions and the tools it reads exist (spec §3.1).
            Func<CommandId, GateAnswer>? holdGate = null;
            var commands = new CommandDispatcher(
                (id, ex) => host.ReportError($"Couldn't finish {CommandLabels.MenuLabel(id)}: {ex.Message}"),
                id => reportUnavailable?.Invoke(id),
                id => EditorFeatureMap.IsEnabled(id, features),
                id => holdGate?.Invoke(id) ?? GateAnswer.Allow
            );
            // A refusal or a warning gives way to the next command (spec §3.1).
            commands.Invoking += _ => editorStatus.ClearMessage();

            // The Image menu's commands and the two colour commands are this workspace's (spec §3.3, D-MA9):
            // they act on this workspace's active document, and two workspaces register the same ids on two
            // dispatchers. The colours they act on stay the session's.
            var imageCommands = new ImageCommandRegistrar(
                commands,
                documents,
                host.DialogHost,
                host.ReportError,
                message => postToUi(() => editorStatus.Say(message)),
                deleteCroppedPixels: () =>
                    EditorFeatureMap.IsEnabled(ToolId.Crop, features)
                    && session.ToolSelection.Options<CropOptionsViewModel>(ToolId.Crop).DeleteCroppedPixels
            );
            imageCommands.Attach();
            undo.Push(imageCommands.Detach);
            commands.Register(
                CommandId.SwapColors,
                () =>
                {
                    session.ColorModel.Swap();
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.ResetColors,
                () =>
                {
                    session.ColorModel.ResetToDefaults();
                    return Task.CompletedTask;
                }
            );
            undo.Push(() =>
            {
                commands.Unregister(CommandId.SwapColors);
                commands.Unregister(CommandId.ResetColors);
            });

            // Assigned once the Free Transform controller exists further down; nothing reads it before the
            // constructor returns, because a command or a close prompt is the only thing that can.
            FreeTransformController? liveTransform = null;

            commands.Register(
                CommandId.ZoomFit,
                () =>
                {
                    canvas.FitToWindow();
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.ZoomActual,
                () =>
                {
                    canvas.ZoomTo(1.0);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.ZoomIn,
                () =>
                {
                    canvas.ZoomStep(1);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.ZoomOut,
                () =>
                {
                    canvas.ZoomStep(-1);
                    return Task.CompletedTask;
                }
            );

            // Forward-declared for the same reason layersModel below is, and assigned at the one point the
            // real coordinator exists — several hundred lines down, after the panel region and the canvas it
            // is built over. Undo has to consult it (decision D49) and undo is registered here, so one of the
            // two has to reach across; a null field the undo locals null-check is far less blast radius than
            // moving the coordinator's construction to suit this registration.
            DevelopSessionCoordinator? developSessions = null;
            // Assigned below with the other status writers, for Undo's message inside Develop.
            Action<string>? sayStatus = null;

            // FR-HIST-01 names four chords, all ShortcutScope.Global and so reachable from the welcome
            // screen with no document open — both locals below tolerate shell.Documents.Active being null.
            // Against this history model "step backward" is the same operation as undo and Ctrl+Y the same
            // as redo, so they share a handler and a predicate rather than getting distinct behaviour they
            // do not have; extracted as named locals instead of four inline lambdas so that sharing does not
            // mean repeating the same four-line predicate at every call site.
            //
            // Undo — and so Ctrl+Alt+Z with it — asks the develop coordinator FIRST (decision D49).
            // Inside Develop both ask Develop's own stack first and never reach the editor's history (D137).
            bool CanUndo() =>
                developSessions?.IsInSession == true || (documents.Active?.Surface is IDocumentSurface s && s.History.CanUndo);
            bool CanRedo() =>
                developSessions?.IsInSession == true || (documents.Active?.Surface is IDocumentSurface s && s.History.CanRedo);

            async Task UndoAsync()
            {
                if (developSessions is { IsInSession: true } develop)
                {
                    if (!develop.TryRestoreApplied())
                        sayStatus?.Invoke(NothingToUndoInDevelop);
                    return;
                }
                if (documents.Active?.Surface is IDocumentSurface surface)
                    await surface.History.UndoAsync(CancellationToken.None);
            }

            async Task RedoAsync()
            {
                if (developSessions is { IsInSession: true } develop)
                {
                    if (!develop.TryRedoApplied())
                        sayStatus?.Invoke(NothingToRedoInDevelop);
                    return;
                }
                if (documents.Active?.Surface is IDocumentSurface surface)
                    await surface.History.RedoAsync(CancellationToken.None);
            }

            commands.Register(CommandId.Undo, UndoAsync, CanUndo);
            commands.Register(CommandId.Redo, RedoAsync, CanRedo);
            commands.Register(CommandId.StepBackward, UndoAsync, CanUndo);
            commands.Register(CommandId.RedoAlt, RedoAsync, CanRedo);

            // The Layer menu and its chords (FR-UI-05). Declared and registered HERE, far above the
            // per-document wiring that assigns the field, because registration used to have to precede
            // MenuBarView.Build below: MenuBarView.Project attaches a command only to a row whose id the
            // dispatcher ALREADY holds, so a layer command registered after the build would light its menu
            // row up and still do nothing when clicked. MenuBarRefresher now binds a row on the first
            // refresh that sees its id registered, and Build ends with one, so this placement is no longer
            // what makes these rows clickable — it is left as it stands because the closures below read the
            // forward-declared field either way. The chords never had that ordering (ShortcutManager
            // resolves the dispatcher on every keypress), but they share these registrations, so there is
            // one route from every gesture to one view-model method.
            //
            // The view-model itself is per-document and is replaced on every switch, so every handler and
            // predicate reads the field through the closure rather than capturing an instance.
            //
            // Merge Down, Merge Visible, Flatten and Rasterize are registered here as of v0.13. They used
            // to be the exception this comment recorded — bound to a chord and a row and registered by
            // nothing — for a reason that was about placement rather than intent: LayersPanelViewModel
            // exposed no merge, and inventing one in the shell would have put a second copy of the panel's
            // gesture-to-command mapping here. That constraint still holds and is what these four honour;
            // the methods now live on the view-model, so the shell only forwards to them.
            LayersPanelViewModel? layersModel = null;

            // FR-SEL-08's toggle, forward-declared for the same reason: RefreshAvailability reads it,
            // and RefreshAvailability is reachable from RunMaskOpAsync below. Assigned once the tool
            // manager it asks about exists.
            QuickMaskToggle? quickMaskToggle = null;

            // Spec §5.3's collapsed-panel summaries. Assigned once the panels and the document plumbing below exist;
            // every refresh of availability refreshes them too, because the same moments move both.
            Action? refreshPanelSummaries = null;

            // Raised wherever a command's availability, a menu label or a checkmark may have moved; the host
            // re-reads them through the dispatcher, CommandLabel and IsChecked.
            // The Layers|Develop switcher's own refresh, assigned once the options bar exists.
            Action? refreshViewSwitch = null;

            void RefreshAvailability()
            {
                AvailabilityChanged?.Invoke(this, EventArgs.Empty);
                quickMaskToggle?.NotifyChanged();
                refreshPanelSummaries?.Invoke();
                refreshViewSwitch?.Invoke();
            }

            // Every hold edge spec §3.1 lists ends here, so the menu, the switcher and the host read the hold again together.
            void RaiseHoldChanged()
            {
                RefreshAvailability();
                HoldChanged?.Invoke();
            }

            bool HasLayerSelection() => layersModel is { } m && m.SelectedIds.Count > 0;

            bool IsSelectedLayerHidden() =>
                layersModel is { SelectedIds: [var only] } m
                && m.Rows.FirstOrDefault(r => r.Id == only) is { Info.IsVisible: false };

            // Ungroup names ONE group rather than acting on a set, so it is offered only where the
            // selection is exactly one row and that row is a group.
            LayerId? SoleSelectedGroup()
            {
                if (layersModel is not { } m || m.SelectedIds.Count != 1)
                    return null;
                var id = m.SelectedIds[0];
                return m.Rows.FirstOrDefault(r => r.Id == id) is { Info.IsGroup: true } ? id : null;
            }

            commands.Register(
                CommandId.NewLayer,
                () => layersModel is { } m ? m.AddEmptyLayerAsync(CancellationToken.None) : Task.CompletedTask,
                () => layersModel is not null
            );
            commands.Register(
                CommandId.DuplicateLayer,
                () => layersModel is { } m ? m.DuplicateSelectedAsync(CancellationToken.None) : Task.CompletedTask,
                HasLayerSelection
            );
            commands.Register(
                CommandId.DeleteLayer,
                () => layersModel is { } m ? m.DeleteSelectedAsync(CancellationToken.None) : Task.CompletedTask,
                HasLayerSelection
            );
            commands.Register(
                CommandId.GroupLayers,
                () => layersModel is { } m ? m.GroupSelectedAsync(CancellationToken.None) : Task.CompletedTask,
                HasLayerSelection
            );
            commands.Register(
                CommandId.UngroupLayers,
                () =>
                    layersModel is { } m && SoleSelectedGroup() is { } group
                        ? m.UngroupAsync(group, CancellationToken.None)
                        : Task.CompletedTask,
                () => SoleSelectedGroup() is not null
            );
            // FR-DOC-15's four remaining operations. Each predicate delegates to the view-model rather than
            // restating the rule here, so the menu row, the chord and the panel's context menu cannot drift
            // apart — and so a row is never offered where the engine is about to throw.
            commands.Register(
                CommandId.MergeDown,
                () => layersModel is { } m ? m.MergeDownAsync(CancellationToken.None) : Task.CompletedTask,
                () => layersModel is { CanMergeDown: true }
            );
            commands.Register(
                CommandId.MergeVisible,
                () => layersModel is { } m ? m.MergeVisibleAsync(CancellationToken.None) : Task.CompletedTask,
                () => layersModel is { CanMergeVisible: true }
            );
            commands.Register(
                CommandId.Flatten,
                () => layersModel is { } m ? m.FlattenAsync(CancellationToken.None) : Task.CompletedTask,
                () => layersModel is not null
            );
            commands.Register(
                CommandId.Rasterize,
                () => layersModel is { } m ? m.RasterizeSelectedAsync(CancellationToken.None) : Task.CompletedTask,
                () => layersModel is { CanRasterizeSelection: true }
            );
            commands.Register(
                CommandId.ClipToBelow,
                () => layersModel is { } m ? m.ToggleClipToBelowAsync(CancellationToken.None) : Task.CompletedTask,
                HasLayerSelection
            );

            // Layer ▸ Transform (FR-XFRM-04): the five orthogonal rotate/flip rows act on the whole layer
            // selection as one undo step (LayersPanelViewModel.RotateSelectedAsync/FlipSelectedAsync). No
            // arbitrary-angle row here — that variant is canvas-only (RotateCanvasArbitrary above).
            //
            // Enablement is CanTransformSelection, not plain HasLayerSelection — see that property's own
            // remarks for why "any raster present" would still enable over a selection the engine refuses
            // whole.
            bool CanTransformLayerSelection() => layersModel is { } m && m.CanTransformSelection;

            commands.Register(
                CommandId.RotateLayer90Cw,
                () =>
                    layersModel is { } m ? m.RotateSelectedAsync(RotationKind.Cw90, CancellationToken.None) : Task.CompletedTask,
                CanTransformLayerSelection
            );
            commands.Register(
                CommandId.RotateLayer90Ccw,
                () =>
                    layersModel is { } m ? m.RotateSelectedAsync(RotationKind.Ccw90, CancellationToken.None) : Task.CompletedTask,
                CanTransformLayerSelection
            );
            commands.Register(
                CommandId.RotateLayer180,
                () =>
                    layersModel is { } m ? m.RotateSelectedAsync(RotationKind.Half, CancellationToken.None) : Task.CompletedTask,
                CanTransformLayerSelection
            );
            commands.Register(
                CommandId.FlipLayerHorizontal,
                () =>
                    layersModel is { } m ? m.FlipSelectedAsync(FlipAxis.Horizontal, CancellationToken.None) : Task.CompletedTask,
                CanTransformLayerSelection
            );
            commands.Register(
                CommandId.FlipLayerVertical,
                () => layersModel is { } m ? m.FlipSelectedAsync(FlipAxis.Vertical, CancellationToken.None) : Task.CompletedTask,
                CanTransformLayerSelection
            );

            // Layer ▸ New Adjustment Layer (FR-DOC-06). Built once here, beside the Layer registrations
            // above, rather than rebuilt per document the way `layersModel` is: AdjustmentCoordinator takes
            // a concrete ILayerEditPort, so re-registering its nine ids on every document switch would hit
            // CommandDispatcher.Register's duplicate-id guard on the second switch. ActiveDocumentEditPort
            // is what makes registering once safe — it resolves the active document's own port at CALL
            // time, never a document captured at construction, which is exactly the failure v0.7a's aac09e9
            // fixed for saving (a coordinator holding a closed document's port). `layersModel` is read
            // through the closure for the same reason the Layer menu's own registrations above do.
            AdjustmentCoordinator? adjustmentCoordinator = null;
            if (features.HasFlag(EditorFeatures.AdjustmentLayers))
            {
                adjustmentCoordinator = new AdjustmentCoordinator(
                    new ActiveDocumentEditPort(() => documents.Active?.Surface.Edit),
                    () =>
                        layersModel?.SelectedIds is [var onlySelectedForAdjustment] ? onlySelectedForAdjustment : (LayerId?)null,
                    id => layersModel?.Select(id, additive: false),
                    message => postToUi(() => editorStatus.Say(message))
                );
                adjustmentCoordinator.Register(commands);
            }

            // Layer ▸ Layer Mask (FR-DOC-10, spec §3.7). Grouped with the plain Layer registrations above
            // rather than beside AdjustmentCoordinator: unlike the nine adjustment ids, these five read and
            // mutate layersModel directly, exactly the way NewLayer/DuplicateLayer/etc. above do, so there is
            // no separate coordinator or port to construct.
            //
            // Every predicate below reads the FIRST selected row only, matching exactly what
            // ToggleMaskStateAsync itself reads (LayersPanelViewModel.cs) — the row a multi-selection's
            // decision is taken from is the row whose state decides whether the menu offers that decision at
            // all, so the label and the enablement never disagree with the action. LayerRowInfo's own
            // contract (Ports/LayerPorts.cs) is why HasMask is read before MaskEnabled/MaskLinked: a false
            // there can mean "no mask" as easily as "a disabled mask."
            LayerRowInfo? FirstSelectedMaskRow()
            {
                if (layersModel is not { } m || m.SelectedIds.Count == 0)
                    return null;
                return m.Rows.FirstOrDefault(r => r.Id == m.SelectedIds[0])?.Info;
            }

            bool CanAddMask() => FirstSelectedMaskRow() is { HasMask: false };

            // Doc 04 / spec §4: AddLayerMaskCommand(FromSelection) refuses with no active selection, and this
            // is disabled in that state too, so the refusal is a backstop rather than the primary answer.
            bool CanAddMaskFromSelection() =>
                CanAddMask() && documents.Active?.Surface.Selection is { HasSelection: true, IsQuickMask: false };

            bool HasSelectedMask() => FirstSelectedMaskRow() is { HasMask: true };

            // ApplyLayerMaskCommand refuses anything that is not a raster layer (MaskCommands.cs:61-65). An
            // adjustment layer's built-in mask (doc 02, spec §3.6) has HasMask true too, which is exactly the
            // case IsAdjustment exists to catch here — IsGroup alone would miss it.
            bool CanApplyMask() =>
                FirstSelectedMaskRow() is { HasMask: true, IsGroup: false, IsAdjustment: false, IsRaster: true };

            // Neither of the menu's other two feeders — OnLayerSelectionChanged (SelectedIds) and
            // OnHistoryChangedForMenu — fires from a mask edit alone: it changes neither the selection nor
            // the history log's shape in a way either feeder listens for (LayersPanelViewModel.Refresh
            // updates each row's Info in place). This is the third feeder these five commands need, so their
            // own enablement and the two dynamic labels below catch up with the state they just changed.
            async Task RunMaskOpAsync(Func<LayersPanelViewModel, Task<CommandResult>> op)
            {
                if (layersModel is not { } m)
                    return;
                await op(m).ConfigureAwait(true);
                RefreshAvailability();
            }

            commands.Register(
                CommandId.AddLayerMaskRevealAll,
                () => RunMaskOpAsync(m => m.AddMaskAsync(new MaskInitialContent.RevealAll(), CancellationToken.None)),
                CanAddMask
            );
            commands.Register(
                CommandId.AddLayerMaskHideAll,
                () => RunMaskOpAsync(m => m.AddMaskAsync(new MaskInitialContent.HideAll(), CancellationToken.None)),
                CanAddMask
            );
            commands.Register(
                CommandId.AddLayerMaskFromSelection,
                () => RunMaskOpAsync(m => m.AddMaskAsync(new MaskInitialContent.FromSelection(), CancellationToken.None)),
                CanAddMaskFromSelection
            );
            commands.Register(
                CommandId.DeleteLayerMask,
                () => RunMaskOpAsync(m => m.DeleteMaskAsync(CancellationToken.None)),
                HasSelectedMask
            );
            commands.Register(
                CommandId.ApplyLayerMask,
                () => RunMaskOpAsync(m => m.ApplyMaskAsync(CancellationToken.None)),
                CanApplyMask
            );
            commands.Register(
                CommandId.ToggleLayerMaskEnabled,
                () => RunMaskOpAsync(m => m.ToggleMaskEnabledAsync(CancellationToken.None)),
                HasSelectedMask
            );
            commands.Register(
                CommandId.ToggleLayerMaskLinked,
                () => RunMaskOpAsync(m => m.ToggleMaskLinkedAsync(CancellationToken.None)),
                HasSelectedMask
            );

            // Space is previewed at the window because key-down runs before focus routing, so the latch
            // opens even when focus sits on the menu bar. It closes in CanvasControl.OnKeyUp, which only
            // the focused control receives — which is why the canvas is Focusable and takes focus on click.
            commands.Register(
                CommandId.TemporaryPan,
                () =>
                {
                    canvas.Input.BeginTemporaryPan();
                    canvas.RefreshCursor();
                    return Task.CompletedTask;
                }
            );

            // The host's menu reads this region's live state through IsChecked; the host docks and adds the
            // pane, in the layout order its builder explains.
            var panels = PanelRegionView.Build(features);

            // Not per-document, unlike Layers/History/Properties below: the tiles invoke command ids, and the
            // preset row reads the active document only at call time (PresetSourceAsync, and the coordinator's
            // ActiveDocumentEditPort), so a document switch leaves nothing stale. Built once and disposed with
            // the window, same as ColorPanelAttachment.
            // The preset row's picture: the one selected layer's thumbnail, or the document composite (C14)
            // when the selection is not one raster layer, so a selected adjustment layer still gives a picture.
            async Task<ThumbnailBitmap?> PresetSourceAsync(int size, CancellationToken ct)
            {
                if (documents.Active is not { } active)
                    return null;
                if (layersModel?.SelectedIds is [var layer])
                {
                    try
                    {
                        var thumb = await active
                            .Surface.Thumbnails.RenderLayerThumbnailAsync(layer, size, ct)
                            .ConfigureAwait(true);
                        if (thumb.HasContent && HasVisiblePixel(thumb))
                            return thumb;
                    }
                    catch (InvalidLayerOperationException)
                    {
                        // The layer went away between the click and the render; the composite still answers.
                    }
                }
                return await active.Surface.RenderCompositeThumbnailAsync(size, ct).ConfigureAwait(true);
            }

            // An empty layer is a real thumbnail with every alpha zero: every preset of it would draw nothing.
            static bool HasVisiblePixel(ThumbnailBitmap thumb)
            {
                var bgra = thumb.Bgra.Span;
                for (int i = 3; i < bgra.Length; i += 4)
                    if (bgra[i] != 0)
                        return true;
                return false;
            }

            IDisposable adjustmentsPanelAttachment =
                features.HasFlag(EditorFeatures.AdjustmentLayers) && adjustmentCoordinator is { } presetCoordinator
                    ? AdjustmentsPanelView.Attach(
                        panels.AdjustmentsHost,
                        commands,
                        new AdjustmentPresetActions(
                            PresetSourceAsync,
                            (kind, preset) => presetCoordinator.CreateAsync(kind, preset),
                            OnFault: (kind, ex) =>
                                host.ReportError(
                                    $"Couldn't finish {(AdjustmentDefaults.Tier1.Contains(kind) ? AdjustmentDefaults.NameFor(kind) : kind.ToString())}: {ex.Message}"
                                )
                        )
                    )
                    : new Attachment(() => { });
            _adjustmentsPanelAttachment = adjustmentsPanelAttachment;
            undo.Push(adjustmentsPanelAttachment.Dispose);

            // Built once, like the Adjustments panel, but where that panel reads the active document only when a tile
            // is used, this one follows ActiveChanged itself: what it reads is this workspace's canvas. Its collapsed
            // header shows its summary (spec §5.3).
            HistogramPanelAttachment? histogramPanel = EditorFeatureMap.IsPanelEnabled(PanelRegionView.HistogramPanelId, features)
                ? HistogramPanelView.Attach(panels.HistogramHost, canvas, documents, postToUi)
                : null;
            void OnHistogramSummaryChanged(object? sender, EventArgs e) =>
                panels.HistogramGroup.HeaderSummary = histogramPanel?.Summary;
            if (histogramPanel is not null)
            {
                histogramPanel.SummaryChanged += OnHistogramSummaryChanged;
                panels.HistogramGroup.HeaderSummary = histogramPanel.Summary;
            }
            IDisposable histogramPanelAttachment = new Attachment(() =>
            {
                if (histogramPanel is null)
                    return;
                histogramPanel.SummaryChanged -= OnHistogramSummaryChanged;
                histogramPanel.Dispose();
            });
            undo.Push(histogramPanelAttachment.Dispose);

            // FR-UI-08. The persisted layout is applied BEFORE anything subscribes below, so restoring a
            // saved state cannot echo back through the handlers as a fresh write or reach a menu refresher
            // that does not exist yet.
            // Develop is a panel like any other here, even though only a Develop view ever shows it:
            // ApplyViewMode reads its saved collapse state on every entry, and a panel absent from this list is
            // a panel whose state nothing ever restores. A session that hides Develop has no such panel.
            string[] panelIds =
            [
                PanelRegionView.HistogramPanelId,
                PanelRegionView.DevelopPanelId,
                PanelRegionView.SlicesPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.HistoryPanelId,
                PanelRegionView.ColorPanelId,
                PanelRegionView.PropertiesPanelId,
                PanelRegionView.AdjustmentsPanelId,
            ];
            var panelLayout = new PanelLayoutController(
                host.Settings,
                [.. panelIds.Where(id => EditorFeatureMap.IsPanelEnabled(id, features))]
            );

            // Widths are doubles and DockPane.Extent is an int — the type seam PanelLayoutController's own
            // doc comment records. Clamped on the way in because settings.json is a user-editable file and
            // DockPane's Extent setter does not clamp; only its resize grip does.
            int SavedPaneExtent() =>
                Math.Clamp(
                    (int)Math.Round(panelLayout.WidthOrDefault(PanelRegionView.RegionId, PanelRegionView.DefaultExtentPx)),
                    panels.Pane.MinExtent,
                    panels.Pane.MaxExtent
                );

            panels.Pane.Extent = SavedPaneExtent();
            panels.Pane.IsOpen = !panelLayout.IsCollapsed(PanelRegionView.RegionId);
            // The saved order, collapse states, the shared group's tab and each panel's visibility (FR-UI-08, spec
            // §5.3), from the one settings record. ApplyViewMode re-asserts the Develop group's IsOpen on every entry,
            // which is why Arrange restores it too.
            panelLayout.Arrange(panels);

            // Spec §5.3's icon strip. Shown only in icon mode with the panels not hidden, and only while the column
            // has something in it; the strip rebuilds itself on the same column change, which it subscribed to first.
            var iconStrip = new PanelIconStrip(panels);
            undo.Push(iconStrip.Dispose);
            void SyncIconStrip() =>
                iconStrip.Root.Visible =
                    _screenMode == EditorScreenMode.PanelsAsIcons && !_panelsHidden && !iconStrip.Entries.IsEmpty;
            panels.ColumnChanged += SyncIconStrip;
            var iconStripAttachment = new Attachment(() => panels.ColumnChanged -= SyncIconStrip);
            undo.Push(iconStripAttachment.Dispose);

            // Spec §5.4's saved layouts. Applying one writes its arrangement over the column's settings and puts the live
            // column in step from them. Capture is silenced while that happens, and the record it ends on becomes the
            // baseline, so applying never reads as a change to write back.
            var layouts = new LayoutLibrary(host.Settings);
            bool applyingLayout = false;
            var capturedPanelLayout = host.Settings.Current.PanelLayout;

            void PutLayoutOnScreen(string name)
            {
                applyingLayout = true;
                try
                {
                    var layout = layouts.Activate(name);
                    panelLayout.Arrange(panels);
                    panels.Pane.Extent = SavedPaneExtent();
                    panels.Pane.IsOpen = !panelLayout.IsCollapsed(PanelRegionView.RegionId);
                    ScreenMode =
                        layout.IconStrip ? EditorScreenMode.PanelsAsIcons
                        : ScreenMode == EditorScreenMode.PanelsAsIcons ? EditorScreenMode.Standard
                        : ScreenMode;
                }
                finally
                {
                    applyingLayout = false;
                }
                capturedPanelLayout = host.Settings.Current.PanelLayout;
                host.PerformLayout();
                RefreshAvailability();
            }

            // Icon mode is part of a layout; canvas-only is a moment, not an arrangement, so entering it captures nothing.
            void OnScreenModeChangedForLayouts(object? sender, EventArgs e)
            {
                if (!applyingLayout && ScreenMode != EditorScreenMode.CanvasOnly)
                    layouts.CaptureActive(ScreenMode == EditorScreenMode.PanelsAsIcons);
            }
            ScreenModeChanged += OnScreenModeChangedForLayouts;
            var layoutAttachment = new Attachment(() => ScreenModeChanged -= OnScreenModeChangedForLayouts);
            undo.Push(layoutAttachment.Dispose);

            CommandId[] layoutCommands =
            [
                CommandId.ApplyLayout1,
                CommandId.ApplyLayout2,
                CommandId.ApplyLayout3,
                CommandId.ApplyLayout4,
            ];
            for (int i = 0; i < layoutCommands.Length; i++)
            {
                string name = LayoutLibrary.BuiltInNames[i];
                commands.Register(
                    layoutCommands[i],
                    () =>
                    {
                        SamplePaneWidth();
                        PutLayoutOnScreen(name);
                        return Task.CompletedTask;
                    }
                );
            }

            // A panel is on screen only when BOTH the region and its own group are open — both groups live in
            // ONE DockPane, so a closed pane hides an expanded group just as thoroughly as collapsing it
            // does. Anything reading "is this panel showing?" has to ask both, which is why this is one
            // named predicate rather than a bare .IsOpen at each call site. A suppressed column (canvas-only, icon mode,
            // panels hidden) shows nothing whatever its pane and groups say, except the one panel the icon strip's
            // flyout has borrowed.
            bool IsPanelShowing(Collapsible group) =>
                ReferenceEquals(iconStrip.OpenGroup, group) || (!panels.PaneSuppressed && panels.Pane.IsOpen && group.IsOpen);

            bool IsPanelEnabledAndShowing(CommandId id, Collapsible group) =>
                EditorFeatureMap.IsEnabled(id, features) && IsPanelShowing(group);

            // Show, rather than merely expand: opening the region is part of showing a panel that lives in
            // it. Without this a toggle clicked while the pane is closed expands a group nobody can see and
            // the row does visibly nothing — and the menu would be back to asserting a state the window does
            // not have, which is the defect this task exists to remove. It is also what makes the plain
            // labels "Layers" and "History" honest: the row shows and hides that panel, which is what a row
            // named after a panel means everywhere else.
            void TogglePanel(Collapsible group)
            {
                if (IsPanelShowing(group))
                {
                    group.IsOpen = false;
                    return;
                }
                panels.Pane.IsOpen = true;
                group.IsOpen = true;
            }

            // With Layers and History sharing one group (spec §5.3), a panel is on screen only while its tab is the
            // shown one: showing it selects that tab, and hiding it collapses the shared group.
            bool IsTabShowing(string panelId, Collapsible ownGroup) =>
                panels.LayersTabs is { } tabs
                    ? IsPanelShowing(panels.LayersGroup) && tabs.ShownTab == panelId
                    : IsPanelShowing(ownGroup);

            void ToggleTab(string panelId, Collapsible ownGroup)
            {
                if (panels.LayersTabs is not { } tabs)
                {
                    TogglePanel(ownGroup);
                    return;
                }
                if (IsTabShowing(panelId, ownGroup))
                {
                    panels.LayersGroup.IsOpen = false;
                    return;
                }
                panels.Pane.IsOpen = true;
                panels.LayersGroup.IsOpen = true;
                tabs.Select(panelId);
            }

            // A group held to one tab (Develop keeps History; a layout can hide either) cannot show the other, and
            // selecting it would persist a tab the person never sees, so that toggle is refused.
            bool CanToggleTab(string panelId) => panels.LayersTabs is not { IsRestricted: true } tabs || tabs.ShownTab == panelId;

            // The canvas measures frames for the panel only while it is on screen (spec §6.1).
            void SyncHistogramShowing()
            {
                if (histogramPanel is not null)
                    histogramPanel.IsShowing = IsPanelShowing(panels.HistogramGroup);
            }

            commands.Register(
                CommandId.TogglePanelHistogram,
                () =>
                {
                    TogglePanel(panels.HistogramGroup);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.TogglePanelSlices,
                () =>
                {
                    TogglePanel(panels.SlicesGroup);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.TogglePanelLayers,
                () =>
                {
                    ToggleTab(PanelRegionView.LayersPanelId, panels.LayersGroup);
                    return Task.CompletedTask;
                },
                () => CanToggleTab(PanelRegionView.LayersPanelId)
            );
            commands.Register(
                CommandId.TogglePanelHistory,
                () =>
                {
                    ToggleTab(PanelRegionView.HistoryPanelId, panels.HistoryGroup);
                    return Task.CompletedTask;
                },
                () => CanToggleTab(PanelRegionView.HistoryPanelId)
            );
            commands.Register(
                CommandId.TogglePanelColor,
                () =>
                {
                    TogglePanel(panels.ColorGroup);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.TogglePanelProperties,
                () =>
                {
                    TogglePanel(panels.PropertiesGroup);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.TogglePanelAdjustments,
                () =>
                {
                    TogglePanel(panels.AdjustmentsGroup);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.CycleScreenMode,
                () =>
                {
                    ScreenMode = NextScreenMode(ScreenMode);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.TogglePanels,
                () =>
                {
                    PanelsHidden = !PanelsHidden;
                    return Task.CompletedTask;
                }
            );

            // Tab on the focused canvas (spec §5.3). Through the dispatcher rather than straight at PanelsHidden, so
            // the command's feature gate and error reporting apply as they do to the menu.
            canvas.TogglePanels = () => _ = commands.InvokeAsync(CommandId.TogglePanels);

            // Persisting the width is PULL, not push: DockPane raises nothing when its extent changes
            // (OpenChanged is its only event), so the shell samples Extent at the defined moments
            // PanelLayoutController's doc comment names — here on every open/close, and at teardown through
            // PanelLayoutAttachment below, which is also the shutdown path.
            // A write that changes nothing would still read as a column change and be captured into the active layout.
            void SamplePaneWidth()
            {
                if (panels.Pane.Extent != SavedPaneExtent())
                    panelLayout.SetWidth(PanelRegionView.RegionId, panels.Pane.Extent);
            }

            void OnSlicesGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.SlicesPanelId, !open);
                RefreshAvailability();
            }

            void OnPaneOpenChanged(bool open)
            {
                SamplePaneWidth();
                panelLayout.SetCollapsed(PanelRegionView.RegionId, !open);
                SyncHistogramShowing();
                RefreshAvailability();
            }

            // No RefreshMenu, unlike the five below: the Window menu carries a toggle for each of those and
            // none for Develop, which is reached by switching view rather than by opening a panel. The write
            // is the whole point — ApplyViewMode re-asserts the Develop group's IsOpen on every entry, so
            // without it a group the person collapsed in-session would spring open again on the next one.
            void OnDevelopGroupOpenChanged(bool open) => panelLayout.SetCollapsed(PanelRegionView.DevelopPanelId, !open);

            void OnLayersGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.LayersPanelId, !open);
                RefreshAvailability();
            }

            void OnHistoryGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.HistoryPanelId, !open);
                RefreshAvailability();
            }

            void OnColorGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.ColorPanelId, !open);
                RefreshAvailability();
            }

            void OnPropertiesGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.PropertiesPanelId, !open);
                RefreshAvailability();
            }

            void OnAdjustmentsGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.AdjustmentsPanelId, !open);
                RefreshAvailability();
            }

            void OnHistogramGroupOpenChanged(bool open)
            {
                panelLayout.SetCollapsed(PanelRegionView.HistogramPanelId, !open);
                SyncHistogramShowing();
                RefreshAvailability();
            }

            panels.Pane.OpenChanged += OnPaneOpenChanged;
            panels.DevelopGroup.OpenChanged += OnDevelopGroupOpenChanged;
            panels.LayersGroup.OpenChanged += OnLayersGroupOpenChanged;
            panels.HistoryGroup.OpenChanged += OnHistoryGroupOpenChanged;
            panels.ColorGroup.OpenChanged += OnColorGroupOpenChanged;
            panels.PropertiesGroup.OpenChanged += OnPropertiesGroupOpenChanged;
            panels.AdjustmentsGroup.OpenChanged += OnAdjustmentsGroupOpenChanged;
            panels.HistogramGroup.OpenChanged += OnHistogramGroupOpenChanged;
            panels.SlicesGroup.OpenChanged += OnSlicesGroupOpenChanged;
            // Every chrome change ends in UpdatePaneVisibility, which raises ColumnChanged.
            panels.ColumnChanged += SyncHistogramShowing;
            iconStrip.OpenPanelChanged += SyncHistogramShowing;
            SyncHistogramShowing();

            void OnLayersTabChanged(string tabId)
            {
                panelLayout.SetActiveTab(PanelRegionView.LayersPanelId, tabId);
                RefreshAvailability();
            }
            if (panels.LayersTabs is { } layersTabs)
                layersTabs.ActiveTabChanged += OnLayersTabChanged;

            var panelLayoutAttachment = new Attachment(() =>
            {
                SamplePaneWidth();
                panels.Pane.OpenChanged -= OnPaneOpenChanged;
                panels.DevelopGroup.OpenChanged -= OnDevelopGroupOpenChanged;
                panels.LayersGroup.OpenChanged -= OnLayersGroupOpenChanged;
                panels.HistoryGroup.OpenChanged -= OnHistoryGroupOpenChanged;
                panels.ColorGroup.OpenChanged -= OnColorGroupOpenChanged;
                panels.PropertiesGroup.OpenChanged -= OnPropertiesGroupOpenChanged;
                panels.AdjustmentsGroup.OpenChanged -= OnAdjustmentsGroupOpenChanged;
                panels.HistogramGroup.OpenChanged -= OnHistogramGroupOpenChanged;
                panels.SlicesGroup.OpenChanged -= OnSlicesGroupOpenChanged;
                panels.ColumnChanged -= SyncHistogramShowing;
                iconStrip.OpenPanelChanged -= SyncHistogramShowing;
                if (panels.LayersTabs is { } tabsToDetach)
                    tabsToDetach.ActiveTabChanged -= OnLayersTabChanged;
            });
            undo.Push(panelLayoutAttachment.Dispose);

            // Edit ▸ Fill's predicate asks this; the Image menu's commands live in ImageCommandRegistrar.
            bool HasActiveDocument() => documents.Active is not null;

            // The session's, shared by the Color panel and every tool.
            var toolColors = session.ToolColors;
            // Content-aware fills and spot heals run in the background, one at a time per document, with
            // their progress in the status bar. A close waits for a document's running one to release its
            // pinned revision, and the Fill row greys while any is queued.
            InpaintRunner? inpaints = EditorFeatureMap.NeedsInpaint(features)
                ? new InpaintRunner(operations, message => postToUi(() => editorStatus.Message = message))
                : null;
            if (inpaints is not null)
                inpaints.Changed += RefreshAvailability;
            bool lastSampleAllLayers = false;

            // Edit ▸ Fill… (FR-SEL-01). Needs a LAYER, not merely a document: the fill writes pixels, so
            // with nothing selected in the panel there is no target and the row should read as unavailable
            // rather than report a refusal after the dialog has been filled in.
            async Task ShowFillDialogAsync(CancellationToken ct)
            {
                if (documents.Active is not { } workspace)
                    return;
                if (layersModel?.SelectedIds is not [var target])
                    return;
                if (IsSelectedLayerHidden())
                {
                    editorStatus.Say(TargetRefusals.LayerHidden);
                    return;
                }
                var fillTarget = layersModel?.ActivePaintTarget ?? PaintTargetKind.LayerPixels;

                bool allowContentAware =
                    features.HasFlag(EditorFeatures.ContentAwareFill)
                    && !(developSessions?.IsDeveloping(workspace) ?? false)
                    && fillTarget == PaintTargetKind.LayerPixels;
                var choice = await FillDialog
                    .AskAsync(host.DialogHost(), allowContentAware, lastSampleAllLayers, ct)
                    .ConfigureAwait(true);
                if (choice is null)
                    return;

                if (choice.IsContentAware)
                {
                    lastSampleAllLayers = choice.SampleAllLayers;
                    _ = inpaints?.StartFillAsync(workspace, choice.BuildContentAwareRequest(target));
                    return;
                }

                var result = await workspace
                    .Surface.Edit.ExecuteAsync(choice.BuildCommand(target, toolColors, fillTarget), ct)
                    .ConfigureAwait(true);
                if (!result.Succeeded)
                    editorStatus.Say(result.Failure?.Message ?? "The fill could not be applied.");
            }

            commands.Register(
                CommandId.Fill,
                () => ShowFillDialogAsync(CancellationToken.None),
                // Greyed while a transform is live, because Sample All Layers reads the composite, which
                // carries the transform's draft; and while a fill already runs on this document.
                () =>
                    HasActiveDocument()
                    && layersModel?.SelectedIds is [_]
                    && !(liveTransform?.IsActive ?? false)
                    && !(documents.Active is { } active && (inpaints?.IsRunning(active.Surface.Id) ?? false))
                    && !(quickMaskToggle?.IsOn ?? false)
            );

            // The context bar's Content-Aware Fill (spec §7.6): the Fill dialog's content-aware choice without the
            // dialog, over the one selected layer, with the Sample All Layers the dialog last used. It greys where
            // Fill greys, in Develop, where the dialog leaves the choice out, and with no selection, which is the hole.
            commands.Register(
                CommandId.ContentAwareFill,
                () =>
                {
                    if (documents.Active is { } target && layersModel?.SelectedIds is [var layer] && inpaints is not null)
                        _ = inpaints.StartFillAsync(target, new ContentAwareFillRequest(layer, lastSampleAllLayers, 1f));
                    return Task.CompletedTask;
                },
                () =>
                    documents.Active is { } active
                    && active.Surface.Selection.HasSelection
                    && layersModel?.SelectedIds is [_]
                    && !(liveTransform?.IsActive ?? false)
                    && !(developSessions?.IsDeveloping(active) ?? false)
                    && !(inpaints?.IsRunning(active.Surface.Id) ?? false)
                    && !(quickMaskToggle?.IsOn ?? false)
            );

            var colorModel = session.ColorModel;
            // `layersModel` is read through the closure rather than captured, for the reason the Layer menu's
            // registrations above give — the document switch replaces the instance. A target is offered only
            // when EXACTLY ONE layer is selected: painting with a multi-selection has no defined target, and
            // silently taking the first would be a wrong answer where a refusal is the honest one.
            //
            // The report sink is POSTED rather than written inline. BrushToolController reports a faulted
            // commit from an async continuation, and which thread that continuation lands on is not worth
            // coupling to: the framework installs Win32UISynchronizationContext over MessageLoop.BeginInvoke
            // at boot (MessageLoop.Initialize), so a chain awaited from the UI thread returns there — but one
            // hop through ConfigureAwait(false) leaves the rest of the chain off-thread with no context left
            // to capture (measured by GuiVerify's ui-thread-context check), and the headless suite runs this
            // builder with neither loop nor context at all. Posting is correct in all three worlds, the same
            // marshalling the per-document panel builds elsewhere in this method go through.
            //
            // ActiveLayerId reads TargetLayer too, so the target it reports cannot drift from the tools' own.
            LayerId? TargetLayer() => layersModel?.SelectedIds is [var only] ? only : null;
            var tools = new ToolManager(
                commands,
                new ToolContext(
                    () => canvas.Workspace?.View ?? new CanvasViewState(1.0, new PointD(0, 0)),
                    canvas.ApplyView,
                    toolColors,
                    () => documents.Active?.Surface.Paint,
                    TargetLayer,
                    () => documents.Active?.Surface.Selection,
                    () => documents.Active?.Surface.Transform,
                    () => documents.Active?.Surface.Text,
                    () => layersModel?.ActivePaintTarget ?? PaintTargetKind.LayerPixels,
                    () => documents.Active?.Surface.Edit,
                    () => documents.Active?.Surface.CanvasSize,
                    id => layersModel?.Select(id, additive: false),
                    canvas.Invalidate,
                    () => documents.Active?.Surface.Shapes,
                    // FR-UI-09's snap, offered to every tool and taken by two. Everything it depends on is
                    // read at the moment of the drag rather than captured here: the guides are undoable
                    // document state, the zoom moves under the gesture, and the toggles are persisted
                    // settings a person can change with the pointer still down.
                    point =>
                        SnapPolicy.Snap(
                            point,
                            new SnapContext(
                                host.Settings.Current.View.SnapEnabled,
                                canvas.Workspace?.View.Scale ?? 1.0,
                                documents.Active?.Surface.CanvasSize ?? default,
                                documents.Active?.Surface.Guides ?? [],
                                features.HasFlag(EditorFeatures.Guides) && host.Settings.Current.View.GuidesVisible,
                                host.Settings.Current.View.GridSpacingDocumentPx,
                                features.HasFlag(EditorFeatures.Grid) && host.Settings.Current.View.GridVisible
                            )
                        ),
                    () => documents.Active?.Surface.Gradient,
                    request =>
                        documents.Active is { } workspace && inpaints is not null
                            ? inpaints.HealAsync(workspace, request)
                            : Task.FromResult(false),
                    () => layersModel?.SelectNextAddedLayers(),
                    IsQuickMask: () => quickMaskToggle?.IsOn ?? false,
                    // Spec §7.7's "document's unit": read per drag, since the unit is a setting a person can
                    // change and the PPI belongs to whichever document is in front.
                    GetLengthUnits: () =>
                        new LengthUnits(
                            host.Settings.Current.View.RulerUnits,
                            documents.Active?.Surface.Ppi ?? LengthUnits.DefaultPpi
                        ),
                    GetSlices: () => documents.Active?.Surface.Slices ?? [],
                    GetSliceSelection: () => _sliceSelection.Selected,
                    // Posted like the report sink below: after a draw both run on the command's thread-pool
                    // continuation, and the selection state and its subscribers are UI-thread only.
                    SetSliceSelection: ids => postToUi(() => _sliceSelection.Set(ids)),
                    RequestSliceRename: id => postToUi(() => BeginSliceRename?.Invoke(id)),
                    GetReadOnlyReason: () => documents.Active?.ReadOnlyReason,
                    ForgetNextAddedLayers: () => layersModel?.ForgetNextAddedLayers()
                ),
                message => postToUi(() => editorStatus.Say(message)),
                // FR-UI-17's recent colours, completed here. The settle point is a COMMITTED stroke, which
                // is what v0.5's findings named for this version, and it is posted for the same reason the
                // report sink above is: the commit continuation runs on a thread-pool thread, and touching
                // a view-model from there is exactly what the port canon exists to prevent.
                () => postToUi(() => colorModel.CommitRecent()),
                // CropToolController's own crop-commit continuation needs the SAME marshalling, for the SAME
                // reason — handed the raw delegate rather than a pre-wrapped closure because, unlike the two
                // above, what it posts (resetting the rect/straighten state) is decided per-commit, inside
                // the controller, not fixed at construction time.
                postToUi,
                selection: session.ToolSelection,
                reportFailure: message => postToUi(() => editorStatus.Message = message)
            );
            tools.Attach();
            undo.Push(tools.Dispose);

            // Assigned once the shortcut manager exists below; Q's handler asks it whether a key started it.
            ShortcutManager? chordSource = null;

            // FR-SEL-08's Q (v0.34 D95): a mode of the active document rather than a rail tool, so the shell, not
            // ToolManager, owns its chord and its menu row.
            if (features.HasFlag(EditorFeatures.QuickMask))
            {
                var quickMask = new QuickMaskToggle(
                    () => documents.Active?.Surface.Selection,
                    () => host.Settings.Current.ToolOptions.QuickMask,
                    () => tools.AnyStrokeInFlight,
                    message => postToUi(() => editorStatus.Say(message)),
                    () => developSessions?.IsDeveloping(documents.Active) != true && !(liveTransform?.IsActive ?? false)
                );
                quickMaskToggle = quickMask;
                commands.Register(
                    CommandId.ToolQuickMask,
                    () => chordSource?.Dispatching is { } chord ? quickMask.ChordAsync(chord.KeyCode) : quickMask.ToggleAsync(),
                    () => quickMask.CanToggle
                );
                canvas.KeyReleased += quickMask.ChordReleased;
                undo.Push(() => canvas.KeyReleased -= quickMask.ChordReleased);
            }

            // The six ids below were bound in ShortcutTable and MenuBarBuilder from the moment the shell
            // was built, and registered by nothing — so Ctrl+A, Ctrl+D, Ctrl+Shift+I and Ctrl+H were dead
            // keys and Select ▸ All/Deselect/Reselect/Inverse were dead rows. Attached here, beside
            // tools.Attach(), because they belong to the same layer: a document-scoped operation reached
            // from a chord. The port getter is read lazily for the same reason ToolContext's are — the
            // document switch replaces the surface.
            // Ctrl+T's modal gesture. It is handed to the canvas as ActiveGesture rather than selected as a
            // tool, so it overrides whatever the rail has highlighted for as long as it is live and gives it
            // back on Enter or Escape. The canvas is told the zoom on the way in because the handle grab
            // radius is a SCREEN affordance, and at 800% a document-unit radius would be unhittable.
            FreeTransformController? freeTransform = EditorFeatureMap.AnyTransform(features)
                ? new FreeTransformController(
                    () => documents.Active?.Surface.Transform,
                    () => layersModel?.SelectedIds is [var onlyLayer] ? onlyLayer : (LayerId?)null,
                    () => documents.Active?.Surface.Selection,
                    message => postToUi(() => editorStatus.Say(message))
                )
                {
                    ReportFailure = message => postToUi(() => editorStatus.Message = message),
                    AllowQuadChords = features.HasFlag(EditorFeatures.DistortPerspective),
                    GetLengthUnits = () =>
                        new LengthUnits(
                            host.Settings.Current.View.RulerUnits,
                            documents.Active?.Surface.Ppi ?? LengthUnits.DefaultPpi
                        ),
                }
                : null;

            liveTransform = freeTransform;

            // The menu is refreshed on both edges because Save, Export As and Copy Merged grey while a
            // transform is live, and a row's enabled flag is a snapshot, not a live read.
            if (freeTransform is not null)
                freeTransform.Ended += () =>
                {
                    canvas.ActiveGesture = null;
                    canvas.Invalidate();
                    canvas.RefreshCursor();
                    RaiseHoldChanged();
                };

            void BeginTransform(TransformStartMode mode)
            {
                if (freeTransform is null)
                    return;
                double scale = canvas.Workspace?.View.Scale ?? 1.0;
                freeTransform.SetViewScale(scale);
                freeTransform.SetPreviewLevel(PyramidLevels.SelectLevel(scale));
                freeTransform.Begin(mode);
                canvas.ActiveGesture = freeTransform.IsActive ? freeTransform : null;
                canvas.Invalidate();
                RaiseHoldChanged();
            }

            // Read when asked, from the states that hold a document, so it cannot drift from them (spec §3.1).
            DocumentHold HoldOf(EditorDocument? document)
            {
                if (document is null)
                    return DocumentHold.NoDocument;
                if (developSessions?.IsDeveloping(document) == true)
                    return DocumentHold.Develop;
                if (!ReferenceEquals(document, documents.Active))
                    return DocumentHold.None;
                if (freeTransform is { IsActive: true })
                    return DocumentHold.Transform;
                return tools.IsTyping ? DocumentHold.Text : DocumentHold.None;
            }

            // The one gate every command passes (spec §3.1). Later rules extend it here, in place.
            GateAnswer GateFor(CommandId id)
            {
                // While text is being typed, Select All, Cut, Copy and Paste act on that text, and Save commits it
                // before saving.
                if (tools.Active is TypeToolController { LiveSession: not null } typing)
                {
                    if (id is CommandId.SelectAll or CommandId.Copy or CommandId.Cut or CommandId.Paste)
                        return GateAnswer.RedirectTo(() => typing.RunTextCommandAsync(id, session.Clipboard));
                    if (id == CommandId.Save)
                        return GateAnswer.RedirectTo(async () =>
                        {
                            if (documents.Active is { } active && await TryReleaseHoldAsync(active).ConfigureAwait(true))
                                await commands.InvokeAsync(CommandId.Save).ConfigureAwait(true);
                        });
                }
                var hold = HoldOf(documents.Active);
                // C in Develop is Develop's own crop, what the Crop slot on Develop's rail runs.
                if (hold == DocumentHold.Develop && id == CommandId.ToolCrop)
                    return GateAnswer.RedirectTo(() => commands.InvokeAsync(CommandId.ToggleDevelopCrop));
                return CommandHoldPolicy.Verdict(id, hold) == HoldVerdict.Allow
                    ? GateAnswer.Allow
                    : GateAnswer.Refuse(CommandHoldPolicy.HoldReason(hold) ?? OutsideDevelopReason);
            }
            holdGate = GateFor;

            // The command's own reason, after the gate's (spec §3.1's order); the hold reasons are the gate's.
            string? ReasonUnavailable(CommandId id) =>
                (id is CommandId.Crop or CommandId.AddLayerMaskFromSelection)
                && documents.Active is { Surface.Selection.IsQuickMask: true }
                    ? "while Quick Mask is on"
                : id == CommandId.Cut && documents.Active is { Surface.Selection.HasSelection: false } ? "with nothing selected"
                : layersModel is { SelectedIds.Count: 0 } ? "with no layer selected"
                : null;

            reportUnavailable = id =>
            {
                string reason = commands.ReasonFor(id) ?? ReasonUnavailable(id) ?? "right now";
                host.Log?.Invoke($"refused {id} hold={HoldOf(documents.Active)} reason={reason}");
                postToUi(() => editorStatus.Say(Unavailable.Message(id, reason)));
            };
            sayStatus = message => editorStatus.Say(message);

            // The History panel's clicks, undo and redo read the same hold (spec §3.1).
            bool MayJumpInHistory()
            {
                var hold = HoldOf(documents.Active);
                if (hold == DocumentHold.None)
                    return true;
                string reason = CommandHoldPolicy.HoldReason(hold) ?? "right now";
                host.Log?.Invoke($"refused History hold={hold} reason={reason}");
                editorStatus.Say($"History isn't available {reason}.");
                return false;
            }

            // A zoom made mid-transform changes how many document pixels the handles' 8 px grab radius
            // covers; read once at Begin, it went stale (v0.32, B21).
            canvas.ViewChanged += (_, _) => freeTransform?.SetViewScale(canvas.Workspace?.View.Scale ?? 1.0);

            var selectionCommands = new SelectionCommandRegistrar(
                commands,
                () => documents.Active?.Surface.Selection,
                message => postToUi(() => editorStatus.Say(message)),
                () => canvas.ExtrasVisible = !canvas.ExtrasVisible,
                () => BeginTransform(TransformStartMode.Free),
                () => BeginTransform(TransformStartMode.Distort),
                () => BeginTransform(TransformStartMode.Perspective),
                () => freeTransform?.CanStartPerspective() ?? false,
                isQuickMask: () => quickMaskToggle?.IsOn ?? false
            );
            selectionCommands.Attach();
            undo.Push(selectionCommands.Detach);
            var modifyCommands = new SelectionModifyCommands(
                commands,
                () => documents.Active?.Surface,
                host.DialogHost,
                message => postToUi(() => editorStatus.Say(message))
            );
            modifyCommands.Attach();
            undo.Push(modifyCommands.Detach);

            // Edit ▸ Cut/Copy/Copy Merged/Paste and Ctrl+X/C/Shift+C/V, dead in every version until now
            // for the same reason the four above were. Attached here, beside them, because they are the same
            // kind of thing: a document-scoped operation reached from a chord. The active layer is the same
            // expression ToolContext.GetTargetLayer is built from, so a copy takes the layer the person is
            // painting on rather than a second, separately-maintained notion of "current".
            //
            // The selection follow-up is POSTED for the same reason the report sink beside it is. In the
            // shipped app the paste continuation already resumes on the UI thread — the framework installs
            // Win32UISynchronizationContext over MessageLoop.BeginInvoke at boot, so PasteAsync's awaits,
            // captured on the UI thread, return there even across a RunContinuationsAsynchronously
            // completion (measured by GuiVerify's ui-thread-context check; v0.10a's "on a thread-pool thread
            // on EVERY paste" was a headless-only measurement). The post keeps LayersPanelViewModel.Select's
            // mutation of _selected — the very list the UI thread reads through SelectedIds in the closure
            // above — correct in the headless suite too, where no loop and no context exist.
            var clipboardCommands = new ClipboardCommandRegistrar(
                commands,
                session.Clipboard,
                () => documents.Active?.Surface,
                () => layersModel?.SelectedIds is [var onlyLayer] ? onlyLayer : (LayerId?)null,
                id => postToUi(() => layersModel?.Select(id, additive: false)),
                message => postToUi(() => editorStatus.Say(message)),
                // FR-INT-01's files clause. Raster layers, not placed ones, per D27 — see PasteFilesCommand's
                // own remarks for the list of everyday operations a PlacedLayer is still refused by.
                new PasteFilesCommand(
                    new EnginePlaceSourcePort(session.Engine.Documents),
                    operations,
                    needsDevelopMessage: showDevelop ? null : DevelopHiddenRawMessage
                ),
                () => freeTransform?.IsActive ?? false,
                isQuickMask: () => quickMaskToggle?.IsOn ?? false,
                developedValue: () => documents.Active is { } active ? developSessions?.DevelopedValue(active) : null,
                operations: operations
            );
            clipboardCommands.Attach();
            undo.Push(clipboardCommands.Detach);

            DevelopCommandRegistrar? developCommands = null;
            if (showDevelop)
            {
                // What turns a Develop view switch into a develop SESSION (spec §3.4). The registrar deliberately
                // writes nothing but the view mode; this is the half that opens the engine session behind it,
                // puts the ten sliders in the panel column, and takes both away again — per document, following
                // the registry rather than the command, because a session belongs to a picture and not to a
                // window.
                var coordinator = new DevelopSessionCoordinator(
                    documents,
                    panels,
                    panelLayout,
                    canvas,
                    session.DevelopPresets,
                    host.ReportError,
                    host.ReportWarning
                );
                coordinator.Attach();
                undo.Push(coordinator.Dispose);
                // The menu's third feeder, beside the active-document switch and the history log below: a preset
                // applied or put back changes Undo's answer without either of those firing.
                coordinator.RestoreAvailabilityChanged += RefreshAvailability;
                coordinator.SessionStateChanged += RaiseHoldChanged;
                coordinator.PendingEditsChanged += _ => RaiseHoldChanged();
                // Assigns the field forward-declared beside the undo registration, which reads it to put a
                // preset application back before it reaches layer history (decision D49).
                developSessions = coordinator;
                coordinator.AskBaseLayerChanged = (document, ct) =>
                    DevelopEntryDialog.AskAsync(host.DialogHost(), document.DisplayTitle, ct);

                var editInEditor = new EditInEditorCommand(coordinator.ExitAfterCommit, host.ReportWarning, operations);
                coordinator.CommitCommand = editInEditor;
                coordinator.Ask = (message, saving, ct) => DevelopLeaveDialog.AskAsync(host.DialogHost(), message, saving, ct);

                // Image ▸ Develop, the tool options bar's Layers|Develop switcher (spec §1.4), backslash's
                // before/after (spec §2.2) and Edit in Editor (spec §4.5). Attached with the other
                // document-scoped registrars, and on the version that introduces each id, so a menu row is live
                // the moment it appears rather than greyed with nothing behind it. The workspace is read lazily,
                // like every other getter here, because the document switch replaces it — and the view mode
                // belongs to the workspace, not to the window.
                developCommands = new DevelopCommandRegistrar(
                    commands,
                    () => documents.Active,
                    // Built after the coordinator, not before it as in v0.18's first cut: backslash asks the
                    // coordinator for the ACTIVE document's open session, so the registrar can no longer be
                    // constructed until there is a coordinator to ask.
                    coordinator.SessionFor,
                    editInEditor,
                    canvas.InvalidateOverlay,
                    // Both reach the preset browser the coordinator privately owns (ruling R21 keeps it private:
                    // one poster, or the next slider nudge silently reverts the preset). Delegates, like the two
                    // lookups above.
                    coordinator.SetComparing,
                    coordinator.SetCommitting,
                    coordinator.ResetActive,
                    coordinator.ToggleCropMode,
                    settleCompareCapture: coordinator.SettleCompareCaptureAsync,
                    confirmLeave: coordinator.ConfirmLeaveAsync,
                    prepareEnter: async document =>
                        await TryReleaseHoldAsync(document).ConfigureAwait(true)
                        && (
                            quickMaskToggle is not { IsOn: true } quickMaskOn
                            || await quickMaskOn.TurnOffAsync().ConfigureAwait(true)
                        )
                );
                developCommands.Attach();
                undo.Push(developCommands.Detach);
            }

            IDisposable colorPanelAttachment = features.HasFlag(EditorFeatures.ColorPanel)
                ? ColorPanelView.Attach(panels.ColorHost, colorModel)
                : new Attachment(() => { });
            undo.Push(colorPanelAttachment.Dispose);

            canvas.ActiveTool = tools.Active;
            canvas.RefreshCursor();

            canvas.ReportRefusal = message => editorStatus.Message = message;

            // v0.34 D96: in Quick Mask only the tools that paint the mask or move the view take a press. The
            // others are refused here, once, rather than in every controller, and so are D138's: a hidden layer
            // and a focused mask refuse here too.
            canvas.RefusePointerDown = id =>
            {
                bool quickMask = quickMaskToggle?.IsOn ?? false;
                if (quickMask && !QuickMaskToggle.Allows(id))
                {
                    editorStatus.Say(QuickMaskToggle.OtherToolRefused);
                    return true;
                }
                // Quick Mask paints the selection, and a live transform owns its own presses.
                if (quickMask || canvas.ActiveGesture is not null)
                    return false;
                if (
                    TargetRefusals.For(id, layersModel?.ActivePaintTarget ?? PaintTargetKind.LayerPixels, IsSelectedLayerHidden())
                    is not { } reason
                )
                    return false;
                editorStatus.Say(reason);
                return true;
            };

            // Spec §7.7: a right click with a painting tool opens its brush picker at the cursor, anchored to the canvas.
            var brushPicker = new BrushPickerHost(canvas, tools);
            canvas.BrushPickerRequested += brushPicker.Open;
            bool brushPickerReleased = false;
            void ReleaseBrushPicker()
            {
                if (brushPickerReleased)
                    return;
                brushPickerReleased = true;
                canvas.BrushPickerRequested -= brushPicker.Open;
                brushPicker.Dispose();
            }
            undo.Push(ReleaseBrushPicker);

            // The refresh is not redundant: assigning ActiveTool changes nothing on screen, so the departing
            // tool's cursor would stay up until the next pointer event moved over the canvas.
            void OnActiveToolChanged(object? sender, EventArgs e)
            {
                canvas.ActiveTool = tools.Active;
                editorStatus.ClearMessage();
                // Unconditional, and deliberately redundant with every controller's own Deactivate
                // repaint: six stale-overlay defects reached this codebase, and two of them were a
                // controller forgetting exactly that call — the chord that switches tools is consumed by
                // ShortcutManager, so no canvas-dispatched event ever fires to repaint the departing
                // tool's chrome away. ToolManager raises ActiveChanged only after the incoming tool is
                // active, so this paints the incoming tool's overlay state; a switch is user-driven and
                // rare, so the repaint costs nothing per frame. Do not remove as redundant.
                canvas.InvalidateOverlay();
                canvas.RefreshCursor();
            }
            tools.ActiveChanged += OnActiveToolChanged;
            var activeToolAttachment = new Attachment(() => tools.ActiveChanged -= OnActiveToolChanged);
            undo.Push(activeToolAttachment.Dispose);
            void OnTextSessionChanged(object? sender, EventArgs e) => RaiseHoldChanged();
            tools.TextSessionChanged += OnTextSessionChanged;
            var textSessionAttachment = new Attachment(() => tools.TextSessionChanged -= OnTextSessionChanged);
            undo.Push(textSessionAttachment.Dispose);
            canvas.SelectionModes = tools.SelectionModes;
            undo.Push(() => canvas.SelectionModes = null);
            undo.Push(() => canvas.ActiveTool = null);

            // The font catalogue is built lazily by the port itself, so this costs nothing until the type
            // tool's strip is first shown — and the strip is what the canvas hands focus back FROM. The
            // canvas must hold keyboard focus to receive WM_CHAR, and every control in the strip takes
            // focus when clicked, so without the callback below choosing a font would leave the person
            // typing into the font picker instead of onto the picture.
            // The stop editor's only entry point. It edits a VALUE — the dialog hands back a model and the
            // options view-model stores it — so nothing here touches a document or spends an undo step.
            async Task ShowGradientEditorAsync(GradientOptionsViewModel gradient)
            {
                var seed = gradient.Authored ?? new GradientStopModel(toolColors.Foreground, toolColors.Background);
                var edited = await GradientEditorDialog
                    .EditAsync(host.DialogHost(), seed, CancellationToken.None)
                    .ConfigureAwait(true);
                if (edited is not null)
                    gradient.Authored = edited;
            }

            // The switcher and Develop's two buttons also grey while a session is still opening or baking.
            bool CanInvokeFromSwitch(CommandId id) =>
                commands.CanExecute(id) && !(developSessions?.IsHandingOver(documents.Active) ?? false);

            var toolOptions = ToolOptionsBarView.Build(
                tools,
                freeTransform,
                features.HasFlag(EditorFeatures.Text) ? new EngineFontCatalogPort(session.Engine.Fonts) : null,
                canvas.TakeFocus,
                gradient => _ = ShowGradientEditorAsync(gradient),
                // Spec §1.4's Layers|Develop switcher. It runs the same two ids Image ▸ Develop binds
                // rather than writing ViewMode itself, so the segment and the menu row cannot drift.
                showDevelop ? new DocumentViewSwitch(documents, id => _ = commands.InvokeAsync(id), CanInvokeFromSwitch) : null,
                // Spec §5.4's layout button. It reads Layouts only when clicked, after construction has finished.
                LayoutMenuView.BuildStripItem(this)
            );
            undo.Push(toolOptions.Attachment.Dispose);
            refreshViewSwitch = () => ToolOptionsBarView.RefreshAvailability(toolOptions);
            // The parts a field commits from. The status bar's zoom field registers below, once it exists.
            var toolOptionsFocus = CanvasFocus.Register(toolOptions.Root, canvas.TakeFocus);
            var paneFocus = CanvasFocus.Register(panels.Pane, canvas.TakeFocus);
            var editorFocusAttachment = new Attachment(() =>
            {
                toolOptionsFocus.Dispose();
                paneFocus.Dispose();
            });
            undo.Push(editorFocusAttachment.Dispose);

            // The write half of FR-UI-04. The session loads and persists the options it shares (spec §3.3);
            // this persists them again at teardown so a host that disposes its settings store before the
            // session still keeps every option. Their values are live, so writing twice writes the same thing.
            var toolOptionsAttachment = new Attachment(() => session.ToolSelection.Persist(host.Settings));

            // First feeder: a gesture — pan, zoom, fit — on the canvas. ApplyView is the one funnel every
            // view change reaches the workspace through (CanvasControl.ApplyView's own remarks), so this
            // single subscription catches all of them without separately hooking the zoom commands. Reads
            // canvas.Workspace back rather than trusting the event always carries one: true today because
            // ApplyView only raises past its own workspace guard, but this checks the invariant instead of
            // assuming it holds forever.
            void OnCanvasViewChanged(object? sender, EventArgs e)
            {
                if (canvas.Workspace is { } workspace)
                    editorStatus.ZoomPercent = workspace.View.Scale * 100.0;
            }
            canvas.ViewChanged += OnCanvasViewChanged;
            var zoomFeedAttachment = new Attachment(() => canvas.ViewChanged -= OnCanvasViewChanged);
            undo.Push(zoomFeedAttachment.Dispose);

            // Spec §5.6: the canvas inside a host with a floating layer above it. Built here, with the canvas inside, so
            // everything added to the overlay below finds it; Canvas keeps its identity, so a host that docks the bare
            // canvas re-parents it and simply goes without the floating chrome.
            var canvasHost = new CanvasHostView(canvas);
            var zoomCapsule = new ZoomCapsule(
                () => _ = commands.InvokeAsync(CommandId.ZoomOut),
                () => _ = commands.InvokeAsync(CommandId.ZoomIn),
                () => _ = commands.InvokeAsync(CommandId.ZoomFit),
                () => _ = commands.InvokeAsync(CommandId.ZoomActual)
            )
            {
                ZoomPercent = editorStatus.ZoomPercent,
                Visible = false,
            };
            canvasHost.Overlay.Add(zoomCapsule);
            canvasHost.OverlayLayout.SetPosition(
                zoomCapsule,
                right: ThemeManager.Current.SpacingMd,
                bottom: ThemeManager.Current.SpacingMd
            );

            // The capsule reads the zoom the status line reads, so the two can never disagree.
            void OnStatusChangedForCapsule(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(EditorStatus.ZoomPercent))
                    zoomCapsule.ZoomPercent = editorStatus.ZoomPercent;
            }
            editorStatus.PropertyChanged += OnStatusChangedForCapsule;
            var zoomCapsuleAttachment = new Attachment(() => editorStatus.PropertyChanged -= OnStatusChangedForCapsule);
            undo.Push(zoomCapsuleAttachment.Dispose);

            // Second feeder (redesign spec §5.5): the hint and the held keys, reported by the canvas whenever
            // either input changes. The first call seeds the status with the tool already assigned above.
            void OnHintInputsChanged(object? sender, EventArgs e)
            {
                editorStatus.Modifiers = canvas.HeldModifiers;
                editorStatus.Hint = canvas.CurrentHint;
            }
            canvas.HintInputsChanged += OnHintInputsChanged;
            OnHintInputsChanged(canvas, EventArgs.Empty);
            var hintFeedAttachment = new Attachment(() => canvas.HintInputsChanged -= OnHintInputsChanged);
            undo.Push(hintFeedAttachment.Dispose);

            var statusLine = StatusLineView.Build(editorStatus);
            undo.Push(statusLine.Attachment.Dispose);

            // The chips open the Color panel's picker only where there is one; swap and reset go through the
            // dispatcher, so they work with or without it (spec §5.1).
            void OpenColorPicker(ColorWell well)
            {
                session.ColorModel.ActiveWell = well;
                panels.Pane.IsOpen = true;
                panels.ColorGroup.IsOpen = true;
            }

            var rail = ToolRailView.Build(
                tools,
                quickMaskToggle,
                new ToolRailOptions(
                    EditorFeatureMap.IsEnabled(CommandId.SwapColors, features) ? session.ToolColors : null,
                    id => _ = commands.InvokeAsync(id),
                    features.HasFlag(EditorFeatures.ColorPanel) ? new Action<ColorWell>(OpenColorPicker) : null
                )
            );
            undo.Push(rail.Subscription.Dispose);
            rail.Root.Width = ToolRailView.RailWidthPx;

            // The Develop rail follows the document in front, re-pointed on a tab switch, the way the options
            // bar's view switcher follows it.
            EditorDocument? railDocument = null;
            void SyncRailView()
            {
                bool develop = railDocument?.ViewMode == DocumentViewMode.Develop;
                rail.SetDevelopView(develop);
                // Develop binds no screen-mode key and canvas-only hides everything that could bring the chrome back,
                // so the person would be left with no way out but committing the develop.
                if (develop && ScreenMode == EditorScreenMode.CanvasOnly)
                    ScreenMode = EditorScreenMode.Standard;
            }
            void OnRailDocumentChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(EditorDocument.ViewMode))
                    SyncRailView();
            }
            void OnRailActiveDocumentChanged(object? sender, EventArgs e)
            {
                if (railDocument is not null)
                    railDocument.PropertyChanged -= OnRailDocumentChanged;
                railDocument = documents.Active;
                if (railDocument is not null)
                    railDocument.PropertyChanged += OnRailDocumentChanged;
                SyncRailView();
            }
            documents.ActiveChanged += OnRailActiveDocumentChanged;
            OnRailActiveDocumentChanged(null, EventArgs.Empty);
            var railViewAttachment = new Attachment(() =>
            {
                documents.ActiveChanged -= OnRailActiveDocumentChanged;
                if (railDocument is not null)
                    railDocument.PropertyChanged -= OnRailDocumentChanged;
            });
            undo.Push(railViewAttachment.Dispose);

            // The rulers (FR-UI-09), docked as SIBLINGS of the canvas rather than as a container around it.
            // That is not a style choice. Every GuiVerify check derives its sample points from
            // CanvasSampling.CanvasRegion, which reads the canvas control's own bounds and works — its own
            // remarks say so — because every control the shell docks is a DIRECT child of the window.
            // Nesting the canvas would break that conversion in every on-screen check at once, silently,
            // with nothing failing to compile.
            var rulerTop = new RulerControl(RulerOrientation.Horizontal);
            var rulerLeft = new RulerControl(RulerOrientation.Vertical);

            // What each ruler measures, resolved PER PAINT rather than pushed on every view change. The
            // canvas already invalidates its neighbours when the view moves, so a pull keeps the scale and
            // the origin from ever being read out of different frames — which is the failure that draws
            // ticks in the right order at the wrong places.
            RulerView? RulerViewFor(RulerOrientation orientation)
            {
                if (canvas.Workspace is not { } workspace)
                    return null;
                var view = workspace.View;
                var settings = host.Settings.Current.View;
                return new RulerView(
                    orientation == RulerOrientation.Horizontal ? view.DocumentOrigin.X : view.DocumentOrigin.Y,
                    view.Scale,
                    workspace.Surface.Ppi,
                    settings.RulerUnits
                );
            }

            rulerTop.View = () => RulerViewFor(RulerOrientation.Horizontal);
            rulerLeft.View = () => RulerViewFor(RulerOrientation.Vertical);

            // Where the canvas begins inside each band, read from the arranged bounds rather than assumed.
            // Both controls are direct children of the same window, so their X/Y are already in one space —
            // which is the same property CanvasSampling.RegionOf relies on, and another reason the rulers
            // are siblings. The left band owns the corner square (it is docked first and takes the full
            // height), so its top is one band above the canvas's; without this the whole vertical ruler is
            // off by exactly ThicknessPx, in the right order, reading as a miscalibration.
            // Since the canvas moved into CanvasHost, "the same space" is the ruler's parent's, reached by accumulating
            // offsets. For a canvas docked beside the rulers that is canvas.X itself.
            rulerTop.CanvasOrigin = () =>
            {
                var (x, y) = OffsetWithin(canvas, rulerTop.Parent);
                return new PointD(x - rulerTop.X, y - rulerTop.Y);
            };
            rulerLeft.CanvasOrigin = () =>
            {
                var (x, y) = OffsetWithin(canvas, rulerLeft.Parent);
                return new PointD(x - rulerLeft.X, y - rulerLeft.Y);
            };

            // Repainted off the SAME signal the status bar's zoom readout consumes, rather than polling:
            // ApplyView is the one funnel every view change reaches the workspace through.
            canvas.ViewChanged += (_, _) =>
            {
                rulerTop.Invalidate();
                rulerLeft.Invalidate();
            };

            // FR-UI-09's guides. One layer serves both drag sources and the paint: a press inside a band
            // pulls a new guide out, a press on the canvas grabs an existing one, and a release back over
            // the band deletes it. Whichever way a drag ends it becomes exactly ONE document command, and so
            // exactly one undo step — a drag that committed per move would fill the history panel with a
            // hundred Move Guide rows and make Ctrl+Z nudge the line by a pixel.
            GuideOverlay? guides = !features.HasFlag(EditorFeatures.Guides)
                ? null
                : new GuideOverlay
                {
                    Source = () => canvas.Workspace?.Surface.Guides ?? [],
                    Visible = () => host.Settings.Current.View.GuidesVisible,
                    Invalidate = canvas.Invalidate,
                    Commit = async drop =>
                    {
                        if (canvas.Workspace?.Surface.Edit is not { } edit)
                            return;
                        DocumentCommand? command = drop.Action switch
                        {
                            GuideDropAction.Add => new AddGuideCommand(drop.Guide),
                            GuideDropAction.Move => new MoveGuideCommand(drop.Guide.Id, drop.Guide.Position),
                            GuideDropAction.Delete => new DeleteGuideCommand(drop.Guide.Id),
                            _ => null,
                        };
                        if (command is null)
                            return;
                        await edit.ExecuteAsync(command).ConfigureAwait(true);
                        // Nothing else would: a guide changes no pixel, so no frame arrives to repaint over.
                        canvas.Invalidate();
                    },
                };
            canvas.Guides = guides;

            // The slice outlines are pure projection too. A slice edit changes no pixel, so nothing repaints the
            // canvas but the SlicesChanged subscription in ShowActiveDocument and the settings listener below.
            canvas.Slices = !features.HasFlag(EditorFeatures.Slices)
                ? null
                : new SliceOverlay
                {
                    Source = () => canvas.Workspace?.Surface.Slices ?? [],
                    Selection = () => _sliceSelection.Selected,
                    CanvasSize = () => canvas.Workspace?.Surface.CanvasSize ?? default,
                    Visible = () => host.Settings.Current.View.SlicesVisible,
                    Invalidate = canvas.Invalidate,
                };

            // The grid reads the same persisted settings the Preferences dialog writes, pulled per paint,
            // so the menu row, the chord and the dialog cannot disagree about what is on or how coarse it is.
            if (features.HasFlag(EditorFeatures.Grid))
                canvas.Grid = () =>
                {
                    var view = host.Settings.Current.View;
                    return new CanvasGrid(view.GridVisible, view.GridSpacingDocumentPx, view.GridSubdivisions);
                };

            // A guide runs PERPENDICULAR to the band it came out of, so its position is a coordinate on that
            // band's cross axis — which is why the band reports the pointer and this resolves it, rather
            // than each ruler carrying a view transform for an axis it does not measure.
            void OnRulerDrag(RulerOrientation from, RulerDragPhase phase, PointD canvasPhysical)
            {
                if (guides is null || canvas.Workspace is not { } workspace)
                    return;
                var orientation = from == RulerOrientation.Horizontal ? GuideOrientation.Horizontal : GuideOrientation.Vertical;
                switch (phase)
                {
                    case RulerDragPhase.Begin:
                        guides.BeginFromRuler(orientation, canvasPhysical, workspace.View);
                        break;
                    case RulerDragPhase.Move:
                        guides.Update(canvasPhysical, workspace.View);
                        break;
                    default:
                        _ = guides.EndAsync(canvasPhysical, workspace.View);
                        break;
                }
            }

            if (guides is not null)
            {
                rulerTop.GuideDrag = (phase, at) => OnRulerDrag(RulerOrientation.Horizontal, phase, at);
                rulerLeft.GuideDrag = (phase, at) => OnRulerDrag(RulerOrientation.Vertical, phase, at);
            }

            // FR-UI-09's three view toggles, dead rows since v0.4. They write through the SAME persisted
            // settings the rulers and the canvas already read, rather than holding state of their own —
            // so the menu, the chords and the Preferences dialog can never disagree about what is on.
            //
            // Rulers additionally change the canvas EXTENT, so hiding them has to refit exactly as opening
            // the panel pane does. PerformLayout is what re-arranges the dock; the refit rides the canvas's
            // own resize path from there.
            // Split from SetRulersVisible so the settings listener further down can apply the VISUAL half
            // without writing the setting back and re-entering PreferencesStore.Changed.
            bool showsRulers = features.HasFlag(EditorFeatures.Rulers);
            void ApplyRulerVisibility(bool visible)
            {
                rulerTop.Visible = showsRulers && visible;
                rulerLeft.Visible = showsRulers && visible;
                host.PerformLayout();
            }

            void SetRulersVisible(bool visible)
            {
                host.Settings.Update(s => s with { View = s.View with { RulersVisible = visible } });
                ApplyRulerVisibility(visible);
            }

            commands.Register(
                CommandId.ToggleRulers,
                () =>
                {
                    SetRulersVisible(!host.Settings.Current.View.RulersVisible);
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.ToggleGuides,
                () =>
                {
                    host.Settings.Update(s => s with { View = s.View with { GuidesVisible = !s.View.GuidesVisible } });
                    canvas.Invalidate();
                    return Task.CompletedTask;
                }
            );
            commands.Register(
                CommandId.ToggleGrid,
                () =>
                {
                    host.Settings.Update(s => s with { View = s.View with { GridVisible = !s.View.GridVisible } });
                    canvas.Invalidate();
                    return Task.CompletedTask;
                }
            );
            // Registered whatever the flag: the dispatcher drops a command its flag disables.
            commands.Register(
                CommandId.ToggleSlices,
                () =>
                {
                    host.Settings.Update(s => s with { View = s.View with { SlicesVisible = !s.View.SlicesVisible } });
                    canvas.Invalidate();
                    return Task.CompletedTask;
                }
            );

            // Spec §7.1: the canvas paints its surround, checkerboard and pixel grid from the persisted view settings,
            // read per paint like the grid; OnEditorSettingsChanged below repaints it on any change to them.
            canvas.ViewOptions = () => host.Settings.Current.View;

            void ChangeView(Func<ViewSettings, ViewSettings> change) =>
                host.Settings.Update(s => s with { View = change(s.View) });

            async Task PickCustomSurroundAsync()
            {
                if (host.DialogHost() is not Window owner)
                    return;
                var view = host.Settings.Current.View;
                var picked = await CanvasSurroundMenu
                    .PickCustomAsync(
                        owner,
                        new Darkraise.Win32UI.Graphics.Color(view.CustomSurroundR, view.CustomSurroundG, view.CustomSurroundB)
                    )
                    .ConfigureAwait(true);
                if (picked is { } color)
                    ChangeView(v =>
                        v with
                        {
                            Surround = CanvasSurround.Custom,
                            CustomSurroundR = color.R,
                            CustomSurroundG = color.G,
                            CustomSurroundB = color.B,
                        }
                    );
            }

            // Spec §7.1's surround menu, built at each right-click from the settings as they are then. Rulers runs the
            // View menu's own command, so their layout half applies too; a host without rulers gets no row.
            canvas.SurroundMenu = () =>
                CanvasSurroundMenu.ShowAtPointer(
                    CanvasSurroundMenu.Build(
                        host.Settings.Current.View,
                        ChangeView,
                        () => _ = PickCustomSurroundAsync(),
                        showsRulers ? () => _ = commands.InvokeAsync(CommandId.ToggleRulers) : null
                    ),
                    canvas
                );

            rulerTop.Visible = showsRulers && host.Settings.Current.View.RulersVisible;
            rulerLeft.Visible = rulerTop.Visible;

            canvas.Visible = false;

            // Until v0.12 this was `() => false`, on the v0.5-era reasoning that no text input existed yet.
            // It did: the Color panel's hex field and every dialog's text and number fields all took typing
            // while every bare-letter tool chord fired through them — and, because Window.PreviewKeyDown
            // runs ahead of focus routing and swallows the paired WM_CHAR, ate the keystroke as well.
            var isTextInputFocused = TextInputFocus.PredicateFor(
                host.FocusedControl,
                // The canvas half. Eighteen of the twenty-six letters are rail chords, so
                // without this the type tool could not type most of the alphabet: the chord
                // would fire AND the character would be swallowed with it.
                () => tools.ActiveToolConsumesTypedCharacters
            );
            var shortcuts = new ShortcutManager(
                commands,
                isTextInputFocused,
                // FR-UI-11's read site. This argument has existed since Stage 8 and nothing ever passed it,
                // so the map the Preferences > Shortcuts page persists reached the running application
                // nowhere: every remap survived a restart in the settings file and changed no key.
                host.Settings.Current.Shortcuts,
                // Spec §4.4's read site, and the same story: ShortcutScope has named Canvas and Develop
                // since Stage 8 and Process read neither, so every editor single-key stayed live in the
                // Develop view -- press B while developing and the brush was picked up behind the panel.
                // Asked of the coordinator, which owns the sessions, rather than of the workspace's view
                // mode: two accounts of "is this document developing" would eventually disagree, and the
                // one that decides whether a key fires has to be the one the develop panel itself follows.
                // Read lazily like every other getter here, because the document switch replaces it.
                () => developSessions?.IsDeveloping(documents.Active) == true ? ShortcutScope.Develop : ShortcutScope.Canvas,
                id => reportUnavailable?.Invoke(id),
                host.IsModalOpen,
                id => EditorFeatureMap.IsEnabled(id, features),
                () => TextInputFocus.ConsumesTypedCharacters(host.FocusedControl())
            );
            chordSource = shortcuts;

            // A rebind takes effect NOW rather than at the next launch. The editor reports a conflict by
            // naming the command that currently holds a chord, and a warning about a map that is not the one
            // running is worse than no warning at all.
            //
            // Subscribed to the store rather than to the page, so a rebind made anywhere -- a reset-all, a
            // future second window -- reaches the router the same way. The last applied map is remembered so
            // the common case (any OTHER preference changing) does no work: PreferencesStore.Changed fires
            // for the theme, the grid and everything else too.
            var appliedShortcuts = host.Settings.Current.Shortcuts;
            var appliedView = host.Settings.Current.View;
            void OnEditorSettingsChanged(object? sender, EventArgs e)
            {
                var current = host.Settings.Current.Shortcuts;
                if (!ReferenceEquals(current, appliedShortcuts))
                {
                    appliedShortcuts = current;
                    // Marshalled for the same reason every other settings listener is (doc 00 rule 5):
                    // Changed is raised synchronously on whichever thread called Update, and the router is
                    // UI state.
                    postToUi(() => shortcuts.Reload(current));
                }

                // Spec §5.4: a change to the column while a layout is active is that layout's change. Every panel change
                // reaches the settings through PanelLayoutController, so a new PanelLayout record is the signal; the
                // capture itself writes only Layouts, so it does not come back through here as a change.
                var panelLayoutNow = host.Settings.Current.PanelLayout;
                if (!applyingLayout && !ReferenceEquals(panelLayoutNow, capturedPanelLayout))
                {
                    capturedPanelLayout = panelLayoutNow;
                    layouts.CaptureActive(ScreenMode == EditorScreenMode.PanelsAsIcons);
                }

                // FR-UI-09's settings, reached from the Preferences dialog rather than the View menu. The
                // menu path has always applied them through SetRulersVisible and the two Toggle commands,
                // which write the setting AND touch the window; a write that arrives any other way reached
                // nothing. SetRulersVisible's own comment claimed "the menu, the chords and the Preferences
                // dialog can never disagree about what is on" — true only once this exists, and v0.17's
                // on-screen check measured the disagreement: hiding the rulers from the dialog moved zero
                // pixels.
                var view = host.Settings.Current.View;
                if (!ReferenceEquals(view, appliedView))
                {
                    bool rulersMoved = view.RulersVisible != appliedView.RulersVisible;
                    appliedView = view;
                    postToUi(() =>
                    {
                        if (rulersMoved)
                            ApplyRulerVisibility(view.RulersVisible);
                        // Guides and the grid are painted BY the canvas from the live settings, so they need
                        // no state pushed into them — only a repaint, which is exactly what their menu
                        // commands do after writing.
                        canvas.Invalidate();
                    });
                }
            }

            host.Settings.Changed += OnEditorSettingsChanged;
            var settingsAttachment = new Attachment(() => host.Settings.Changed -= OnEditorSettingsChanged);
            undo.Push(settingsAttachment.Dispose);

            // Doc 12: changing the active document is a workspace lifecycle operation, not a view swap. Only
            // the active workspace may hold a subscribed frame pump and the canvas's retained bitmap, so the
            // canvas has to be repointed on every change — and ActiveChanged carries no argument, with
            // Documents.Active already naming the incoming one by the time it fires, so the outgoing
            // workspace is tracked here.
            EditorDocument? shown = null;
            // The Layers context menu's size rows write the setting; the subscription below applies it.
            void ChooseLayerThumbnailSize(LayerThumbnailSize size) =>
                host.Settings.Update(settings => settings with { LayerThumbnailSize = size });
            IDisposable? layersViewAttachment = null;
            HistoryPanelViewModel? historyModel = null;
            IDisposable? historyViewAttachment = null;
            PropertiesPanelViewModel? propertiesModel = null;
            IDisposable? propertiesViewAttachment = null;
            SurfaceSliceFeed? slicesFeed = null;
            SlicesPanelViewModel? slicesModel = null;
            SlicesPanelAttachment? slicesViewAttachment = null;

            // The ordering guard for the two deferred panel builds below. Both are posted, so a synchronous
            // disposal of LayersPanelAttachment/HistoryPanelAttachment can run BEFORE the closure it is meant
            // to undo — at which point an unguarded closure would construct a view-model and a control that
            // nobody owns any more, hanging a per-document subscription off a disposed shell. Set by the
            // attachment, read by the closure: whichever runs last leaves nothing built. A flag rather than
            // posting the disposal itself, because a caller disposing at shutdown has no pump left to drain a
            // posted teardown on — the sample-and-write that PanelLayoutAttachment performs is on the same
            // path and must not depend on one either. Two flags, not one, because the two attachments are
            // separate handles and a caller may dispose them one at a time.
            bool layersDetached = false;
            bool historyDetached = false;
            bool propertiesDetached = false;
            bool slicesDetached = false;

            // The menu's second feeder. Undo and Redo are the only rows whose enabled state can change
            // WITHOUT the active document changing. The history log is one of the two things that change
            // it — the other is a preset applied or put back inside a develop session, which
            // DevelopSessionCoordinator.RestoreAvailabilityChanged feeds separately — so the subscription
            // follows the active document the same way the panels above do. Held in a field rather than
            // re-derived at detach time because the outgoing document is already gone from the registry by
            // the time this handler runs.
            // Re-evaluates the Layer menu when the panel's selection moves, and now also closes the loop
            // onto the Properties panel (task 9): whichever row the selection settles on decides Select or
            // Clear on `propertiesModel`, via AdjustmentSelectionBinder. Extended in place rather than given
            // a second subscription of its own — see AdjustmentSelectionBinder's own remarks — and named
            // rather than inline so the same handler can be unsubscribed from the outgoing view-model on a
            // document switch and at teardown, matching every other subscription in this type.
            void OnLayerSelectionChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName != nameof(LayersPanelViewModel.SelectedIds))
                    return;
                RefreshAvailability();
                if (layersModel is { } layers && propertiesModel is { } props)
                    _ = SyncPropertiesAndRelayout(layers, props);
            }

            // Every history move arrives as a refresh of the rows, so the open adjustment's values follow an undo.
            void OnLayerRowsRefreshed(object? sender, EventArgs e)
            {
                if (layersModel is { } layers && propertiesModel is { } props)
                    AdjustmentSelectionBinder.ResyncValues(layers, props);
            }

            // Why this exists: PropertiesPanelView.Attachment's constructor gives `_formHost` its first,
            // non-zero size immediately (the "Select an adjustment layer to edit it." placeholder), and a
            // later Rebuild() swaps in a real field form of a completely different shape. When this fix
            // landed, ContainerControl.Add only walked up to re-measure a host while the container being
            // added to was still UNMEASURED (zero-sized), so nothing ever re-measured _formHost again and
            // the Properties Collapsible's height stayed pinned to whatever the placeholder needed — a
            // person's click on a field outside that stale box reached whatever panel group sat underneath.
            // ContainerControl.Add now calls RequestHostLayoutIfNeeded, which also walks up when an
            // already-measured container's content no longer FITS its current size, so the framework closes
            // that gap on its own. This call is kept deliberately rather than removed: it is narrowly
            // scoped, it is what the on-screen check exercises, and the framework walk-up handles growth
            // only (never shrinkage) and skips a walk-up it has already tried at this exact size.
            async Task SyncPropertiesAndRelayout(LayersPanelViewModel layers, PropertiesPanelViewModel props)
            {
                // A sync must never crash the shell (global constraint). Swallowed rather than routed
                // to reportError, matching AdjustmentSelectionBinder.SyncAsync's own remarks on its
                // ReleaseAsync catch: this runs on a selection change and, since Finding 1's fix, on a
                // document switch or first open too — never on a gesture a person is mid-way through —
                // so there is no in-progress action for a dialog to explain, and one call site (the
                // document-switch closure below) can fire before any window is even showing a document.
                try
                {
                    await AdjustmentSelectionBinder.SyncAsync(layers, props).ConfigureAwait(true);
                    host.PerformLayout();
                }
                catch
                {
                    // See the remarks above: intentionally unreported.
                }
            }

            IHistoryFeed? menuHistory = null;
            // The snapshot the menu subscription is handed, kept for the History summary: the feed's own Snapshot
            // property rebuilds the whole log on every read.
            HistorySnapshot? lastHistorySnapshot = null;
            void OnHistoryChangedForMenu(HistorySnapshot snapshot)
            {
                lastHistorySnapshot = snapshot;
                if (tools.Active is CropToolController crop)
                    crop.ResetFrame();
                RefreshAvailability();
            }

            // The layer tree the summaries count, followed across document switches like the history above.
            ILayerTreeSource? summaryLayers = null;
            void OnLayersChangedForSummary() => refreshPanelSummaries?.Invoke();

            // The slices the overlay draws, followed across document switches like the history above. The event may
            // fire off the UI thread, and the canvas is UI state.
            IDocumentSurface? sliceSurface = null;
            void OnSlicesChangedForCanvas() =>
                postToUi(() =>
                {
                    _sliceSelection.Prune(sliceSurface?.Slices ?? []);
                    canvas.Invalidate();
                });
            _sliceSelection.Changed += () =>
            {
                SliceSelectionChanged?.Invoke(this, EventArgs.Empty);
                postToUi(canvas.Invalidate);
            };

            // One set for both footers: the Layers and Properties buttons run the same gated layer commands.
            var layerActions = new LayerActions(
                id => _ = commands.InvokeAsync(id),
                commands.CanExecute,
                id => EditorFeatureMap.IsEnabled(id, features)
            );
            void ShowActiveDocument(EditorDocument? incoming)
            {
                if (ReferenceEquals(shown, incoming))
                    return;

                // The registry has already performed the engine-side half of the transition before raising
                // this (DocumentRegistry.SetActive and CloseAsync both suspend the outgoing frame source and
                // resume the incoming one). Both calls are idempotent guards, so repeating them costs
                // nothing and keeps the invariant true for any future raiser that does not.
                // Abandon anything the outgoing document still had open BEFORE repointing the canvas: a
                // stroke, a marquee or a move left live would otherwise hold the engine's one interactive
                // session and refuse the first gesture made on the incoming document. This is v0.5's
                // carried-forward handle-release debt, and v0.6's one-session-at-a-time move and transform
                // are what turned it from wasted work into a refusal a person would see.
                tools.CancelActiveGesture();
                if (freeTransform is { IsActive: true })
                {
                    freeTransform.Deactivate();
                    canvas.ActiveGesture = null;
                }

                shown?.Deactivate();
                shown = incoming;

                // Releases the outgoing pump and the retained bitmap before subscribing a pump to the
                // incoming source. Ordered after the suspend so nothing can publish into a pump that is
                // about to be torn down, and it runs while the outgoing frame source is still alive:
                // CloseAsync raises ActiveChanged BEFORE it disposes the workspace.
                canvas.Workspace = incoming;
                incoming?.Activate();
                // Once per document (v0.32, §3.4): wide enough for its largest coordinate, never resized by
                // zoom, so it cannot loop with auto-fit.
                if (incoming is not null)
                {
                    int thickness = RulerControl.ThicknessFor(incoming.Surface.CanvasSize);
                    rulerLeft.Width = thickness;
                    rulerTop.Height = thickness;
                }

                // The layers panel is per-document too, torn down and rebuilt alongside the canvas repoint
                // above: its view-model is constructed straight from the incoming document's own ports, so
                // there is nothing valid for it to show once that document is gone.
                //
                // Deferred via MessageLoop.BeginInvoke — the same marshalling DocumentLayerTreeSource
                // already uses to post from an engine thread — rather than run inline here: this handler's
                // own job is the canvas's first frame (the repoint above, the fit and the input reset
                // below), and constructing a view-model, building a TreeView and running the
                // Panel.PerformLayout/Invalidate pair inside Attach is real synchronous work this hot path
                // does not need in order to finish ITS part. Confirmed safe to post here rather than run
                // inline: DarkraiseApplication.Run (the base every DarkraiseApplication, including this
                // one, shares) calls MessageLoop.Initialize, then OnStarted — where both shipping callers
                // (DarkfotoApplication.OnStarted, the GuiVerify harness's own App.OnStarted) call this
                // Build — then MessageLoop.Run, so a BeginInvoke queued from in here always drains on the
                // very first pump once the loop starts, exactly the sequencing the harness's own
                // CheckRunner.RunAll already relies on. Dispose-then-rebuild stays together in ONE posted
                // action rather than splitting the dispose out to run synchronously: two document switches
                // queued back-to-back before the first switch's construction has even run would otherwise
                // let the second switch's synchronous dispose find nothing yet to dispose, and then
                // overwrite the field — leaking the first TreeView instead of tearing it down. Keeping both
                // halves in the same closure means whichever one runs later always disposes exactly what
                // the one before it built, regardless of how many switches pile up in the queue.
                postToUi(() =>
                {
                    if (layersModel is not null)
                    {
                        layersModel.PropertyChanged -= OnLayerSelectionChanged;
                        layersModel.RowsRefreshed -= OnLayerRowsRefreshed;
                    }
                    layersViewAttachment?.Dispose();
                    layersModel?.Dispose();
                    layersViewAttachment = null;
                    layersModel = null;
                    if (incoming is not null && !layersDetached)
                    {
                        layersModel = new LayersPanelViewModel(
                            incoming.Surface.Layers,
                            incoming.Surface.Edit,
                            features.HasFlag(EditorFeatures.LayersPanel) ? incoming.Surface.Thumbnails : null,
                            scrub: incoming.Surface.LayerScrub
                        );
                        layersModel.PropertyChanged += OnLayerSelectionChanged;
                        layersModel.RowsRefreshed += OnLayerRowsRefreshed;
                        layersModel.ThumbnailMaxSize = LayersPanelViewModel.ThumbnailMaxSizeFor(
                            host.Settings.Current.LayerThumbnailSize
                        );
                        // Before the Attach, not after: LayersPanelView rebuilds its tree from the model's
                        // ROWS changing, and a selection change alone raises nothing it listens to — so a
                        // selection made after the attach would be held by the model and shown by nothing.
                        layersModel.SelectTopLayerIfNoneSelected();
                        if (features.HasFlag(EditorFeatures.LayersPanel))
                            layersViewAttachment = LayersPanelView.Attach(
                                panels.LayersHost,
                                layersModel,
                                layerActions,
                                host.Settings.Current.LayerThumbnailSize,
                                ChooseLayerThumbnailSize
                            );
                    }

                    // The menu's third feeder. Four of the five Layer rows are enabled by the SELECTION,
                    // which changes without the active document changing and without touching the history
                    // log — so neither of the two feeders above sees it. This one covers both moments the
                    // Layer menu's answer moves: the document arriving (New Layer becomes possible at all)
                    // and, through the subscription just made, every later click in the panel.
                    RefreshAvailability();
                });

                // The history panel is per-document too, following the exact same lifecycle and the same
                // deferral as the layers panel immediately above, for the same reasons: its view-model reads
                // straight off the incoming document's own port, and dispose-then-rebuild has to stay inside
                // the one posted closure so two rapid switches queued before either has drained cannot leak a
                // ListBox the way a split sync-dispose/deferred-build would.
                postToUi(() =>
                {
                    historyViewAttachment?.Dispose();
                    historyModel?.Dispose();
                    historyViewAttachment = null;
                    historyModel = null;
                    if (incoming is not null && !historyDetached && features.HasFlag(EditorFeatures.HistoryPanel))
                    {
                        historyModel = new HistoryPanelViewModel(incoming.Surface.History, MayJumpInHistory);
                        historyViewAttachment = HistoryPanelView.Attach(panels.HistoryHost, historyModel);
                    }

                    // The Slices panel follows the same lifecycle. Its feed posts, because the surface raises its
                    // slice changes on an engine thread and the panel is controls.
                    DetachSlicesPanel();
                    if (
                        incoming is not null
                        && !slicesDetached
                        && EditorFeatureMap.IsPanelEnabled(PanelRegionView.SlicesPanelId, features)
                    )
                    {
                        slicesFeed = new SurfaceSliceFeed(incoming.Surface, postToUi);
                        slicesModel = new SlicesPanelViewModel(
                            slicesFeed,
                            _sliceSelection,
                            incoming.Surface.Edit,
                            message => postToUi(() => editorStatus.Message = message)
                        );
                        slicesViewAttachment = SlicesPanelView.Attach(
                            panels.SlicesHost,
                            slicesModel,
                            SlicesPanel,
                            ZoomToSlice,
                            RevealSlice
                        );
                        BeginSliceRename = slicesViewAttachment.BeginRename;
                    }
                });

                // The Properties panel is per-document too, following the exact same lifecycle and the same
                // deferral as the layers/history panels above, for the same reasons: its view-model reads
                // straight off the incoming document's own Scrub/Histogram ports, and dispose-then-rebuild
                // has to stay inside the one posted closure so two rapid switches queued before either has
                // drained cannot leak a control subtree the way a split sync-dispose/deferred-build would.
                postToUi(() =>
                {
                    propertiesViewAttachment?.Dispose();
                    propertiesModel = null;
                    propertiesViewAttachment = null;
                    if (incoming is not null && !propertiesDetached && features.HasFlag(EditorFeatures.AdjustmentLayers))
                    {
                        propertiesModel = new PropertiesPanelViewModel(incoming.Surface.Scrub, incoming.Surface.Histogram);
                        // The footer's layer buttons act on the shown layer: the Layers selection, through the same
                        // gated commands the Layers footer gets, and the Layers eye's own toggle.
                        propertiesViewAttachment = PropertiesPanelView.Attach(
                            panels.PropertiesHost,
                            propertiesModel,
                            new PropertiesFooter(
                                layerActions,
                                incoming.Surface.Layers,
                                id =>
                                    layersModel is { } layers ? layers.ToggleVisibilityAsync(id, alt: false) : Task.CompletedTask
                            )
                        );

                        // The layers closure above already ran SelectTopLayerIfNoneSelected, which
                        // fired OnLayerSelectionChanged — but propertiesModel was still the OUTGOING
                        // document's model then (or null, on the very first document), so that sync
                        // landed nowhere. Now that the incoming document's own propertiesModel exists,
                        // sync it against whatever selection the layers closure settled on: this is
                        // what makes reopening a .dfp whose top layer is an adjustment show that
                        // layer's editor immediately, rather than only after a click. Reads layersModel
                        // through the closure, matching the null guard layersPanelAttachment's own
                        // detach race can leave behind if the shell is torn down while this closure is
                        // still queued.
                        if (layersModel is not null)
                            _ = SyncPropertiesAndRelayout(layersModel, propertiesModel);
                    }
                });

                // Not automatic, and not the incoming document's to inherit: the canvas holds a pan anchor,
                // a Space latch and wheel residue. A drop activates each document it opens and can do so
                // mid-gesture, and a keyboard tab switch changes the document without moving the pointer, so
                // without this the anchor carries onto the incoming document and it pans on the next hover
                // move.
                canvas.ResetInput();

                // Ahead of the fit below, never after it: FitToWindow measures the canvas, DockLayout skips
                // invisible children when it arranges, and the canvas is hidden while the welcome view is
                // up — so a fit issued first would silently no-op on an unarranged surface. Showing is what
                // arranges it, and synchronously (Control.Visible -> RequestHostLayout -> PerformLayout).
                canvas.Visible = incoming is not null;
                zoomCapsule.Visible = incoming is not null;

                // A picture opens fitted to the window (FR-UI-01, and v0.1's headline). Here is the one
                // place that is true from, so it holds for every route to a new document rather than only
                // for the two that go through OpenCoordinator — a dropped file used to arrive showing its
                // top-left corner at 100%.
                //
                // Per-document zoom is what a tab strip is for, so coming back to a picture you left at
                // 400% must show it at 400% rather than refit it. Both conditions below are the workspace's
                // own answer rather than a set of already-displayed documents kept here, which would have to
                // be pruned as tabs close.
                //
                // HasChosenView covers a document's first display. ViewIsAutoFit covers every later one for
                // a picture nobody has zoomed: the canvas refits itself when its own width changes
                // (CanvasControl.ArrangeOverride), but only for the document it is showing at the time, and
                // switching tabs does not change its bounds — so opening the panel region while another tab
                // is up would otherwise leave this one fitted for a canvas that no longer exists, showing a
                // crop. A zoom or a pan clears that flag, so this arm cannot override a view anyone chose.
                if (incoming is { HasChosenView: false } or { ViewIsAutoFit: true })
                    canvas.FitToWindow();

                // Both halves of the status bar are per-workspace, and neither is automatic: zoom fed only
                // by gestures would keep advertising the outgoing document's after a switch (the gesture
                // feeder above never fires on its own on a switch), and the summary fed only at open time
                // would keep describing whatever was active several tabs ago — this is the second feeder
                // (D43), alongside the gesture one above. It runs after the fit so a document that has just
                // been fitted advertises the scale it was actually fitted to.
                //
                // With nothing open (incoming is null) this feeds 100% for zoom — no picture on screen
                // makes any percentage more true than another — and null for Document, which
                // DocumentSummary already renders as "".
                editorStatus.ZoomPercent = (incoming?.View.Scale ?? 1.0) * 100.0;
                editorStatus.Document = incoming is null
                    ? null
                    : new DocumentStatus(incoming.Surface.CanvasSize, incoming.Surface.Depth, incoming.Surface.Profile);

                // Repoint the menu's history subscription and re-evaluate the whole bar. Both halves are
                // needed: a switch changes Undo's answer immediately, and the incoming document's own log is
                // what changes it from then on.
                if (menuHistory is not null)
                    menuHistory.Changed -= OnHistoryChangedForMenu;
                menuHistory = incoming?.Surface.History;
                lastHistorySnapshot = menuHistory?.Snapshot;
                if (menuHistory is not null)
                    menuHistory.Changed += OnHistoryChangedForMenu;
                if (summaryLayers is not null)
                    summaryLayers.Changed -= OnLayersChangedForSummary;
                summaryLayers = incoming?.Surface.Layers;
                if (summaryLayers is not null)
                    summaryLayers.Changed += OnLayersChangedForSummary;
                if (sliceSurface is not null)
                    sliceSurface.SlicesChanged -= OnSlicesChangedForCanvas;
                sliceSurface = canvas.Slices is null ? null : incoming?.Surface;
                if (sliceSurface is not null)
                    sliceSurface.SlicesChanged += OnSlicesChangedForCanvas;
                _sliceSelection.Clear();
                RefreshAvailability();
                RaiseHoldChanged();
            }

            var menuHistoryAttachment = new Attachment(() =>
            {
                if (menuHistory is not null)
                    menuHistory.Changed -= OnHistoryChangedForMenu;
            });
            undo.Push(menuHistoryAttachment.Dispose);
            var sliceAttachment = new Attachment(() =>
            {
                if (sliceSurface is not null)
                    sliceSurface.SlicesChanged -= OnSlicesChangedForCanvas;
                sliceSurface = null;
            });
            undo.Push(sliceAttachment.Dispose);

            // A swatch and the hex while the Color group is collapsed. Display-only: a press on it is the
            // header's, so the group still opens from anywhere in its header. Outlined like every swatch
            // (range-pickers.md), or a black foreground disappears into a dark header.
            var colorSwatch = new Panel
            {
                Width = EditorMetrics.ChipSize,
                Height = EditorMetrics.ChipSize,
                IsHitTestVisible = false,
                ShowBorder = true,
            };
            var colorHex = new Label
            {
                TextColor = ThemeColor.Subtle,
                FontSizeKind = FontSize.Small,
                IsHitTestVisible = false,
            };
            var colorSummary = new Inline { Gap = StackGap.Xs, IsHitTestVisible = false };
            colorSummary.Add(colorSwatch);
            colorSummary.Add(colorHex);
            panels.ColorGroup.HeaderSummaryContent = colorSummary;

            void RefreshPanelSummaries()
            {
                var rows = shown?.Surface.Layers.Rows ?? [];
                LayerId? active = layersModel is { SelectedIds: [var first, ..] } ? first : null;
                string layers = shown is null ? "" : PanelSummaries.Layers(rows, active);
                string history = shown is null ? "" : PanelSummaries.History(lastHistorySnapshot);
                if (panels.LayersTabs is { } tabs)
                {
                    panels.LayersGroup.HeaderSummary = tabs.ShownTab == PanelRegionView.HistoryPanelId ? history : layers;
                }
                else
                {
                    panels.LayersGroup.HeaderSummary = layers;
                    panels.HistoryGroup.HeaderSummary = history;
                }
                panels.PropertiesGroup.HeaderSummary = PanelSummaries.Properties(rows, active);
                panels.AdjustmentsGroup.HeaderSummary = PanelSummaries.Adjustments;
                var foreground = toolColors.Foreground;
                colorHex.Text = PanelSummaries.Color(foreground);
                colorSwatch.BackgroundColor = new Darkraise.Win32UI.Graphics.Color(foreground.R, foreground.G, foreground.B);
            }

            void OnToolColorsChangedForSummary(object? sender, PropertyChangedEventArgs e) => RefreshPanelSummaries();
            toolColors.PropertyChanged += OnToolColorsChangedForSummary;
            refreshPanelSummaries = RefreshPanelSummaries;
            var summaryAttachment = new Attachment(() =>
            {
                refreshPanelSummaries = null;
                toolColors.PropertyChanged -= OnToolColorsChangedForSummary;
                if (summaryLayers is not null)
                    summaryLayers.Changed -= OnLayersChangedForSummary;
                summaryLayers = null;
            });
            undo.Push(summaryAttachment.Dispose);
            RefreshPanelSummaries();

            // Reads layersViewAttachment/layersModel through the closure rather than a value captured now:
            // ShowActiveDocument replaces both on every later document switch, and this handle's job is
            // to release whichever pair is current whenever the caller finally disposes it — exactly the
            // Attachment pattern the host's TitleAttachment/StatusBarAttachment use.
            // The flag is raised BEFORE the dispose, so a build closure still sitting in the queue at this
            // moment tears down whatever it finds and rebuilds nothing.
            var layersPanelAttachment = new Attachment(() =>
            {
                layersDetached = true;
                if (layersModel is not null)
                {
                    layersModel.PropertyChanged -= OnLayerSelectionChanged;
                    layersModel.RowsRefreshed -= OnLayerRowsRefreshed;
                }
                layersViewAttachment?.Dispose();
                layersModel?.Dispose();
                layersViewAttachment = null;
                layersModel = null;
            });
            undo.Push(layersPanelAttachment.Dispose);

            // Spec §6.3: a size change reaches the open document's rows and renders at once, wherever it was written.
            // The last posted size is remembered, so any other settings write does no work. Changed is raised on the
            // writing thread and two writers' posts can reach the UI thread in either order, so the writer and the post
            // both read the setting under one lock, and the post applies the size current when it runs.
            var thumbnailSizeGate = new Lock();
            var postedThumbnailSize = host.Settings.Current.LayerThumbnailSize;
            void ApplyCurrentThumbnailSize()
            {
                LayerThumbnailSize size;
                lock (thumbnailSizeGate)
                {
                    size = host.Settings.Current.LayerThumbnailSize;
                    postedThumbnailSize = size;
                }
                if (layersModel is { } model)
                    model.ThumbnailMaxSize = LayersPanelViewModel.ThumbnailMaxSizeFor(size);
                if (layersViewAttachment is { } view)
                    LayersPanelView.SetThumbnailSize(view, size);
            }
            void OnLayerThumbnailSettingChanged(object? sender, EventArgs e)
            {
                lock (thumbnailSizeGate)
                {
                    var size = host.Settings.Current.LayerThumbnailSize;
                    if (size == postedThumbnailSize)
                        return;
                    postedThumbnailSize = size;
                }
                postToUi(ApplyCurrentThumbnailSize);
            }
            host.Settings.Changed += OnLayerThumbnailSettingChanged;
            var layerThumbnailSettingAttachment = new Attachment(() => host.Settings.Changed -= OnLayerThumbnailSettingChanged);
            undo.Push(layerThumbnailSettingAttachment.Dispose);

            // Mirrors layersPanelAttachment immediately above, for historyViewAttachment/historyModel.
            var historyPanelAttachment = new Attachment(() =>
            {
                historyDetached = true;
                historyViewAttachment?.Dispose();
                historyModel?.Dispose();
                historyViewAttachment = null;
                historyModel = null;
            });
            undo.Push(historyPanelAttachment.Dispose);

            void DetachSlicesPanel()
            {
                BeginSliceRename = null;
                slicesViewAttachment?.Dispose();
                slicesModel?.Dispose();
                slicesFeed?.Dispose();
                slicesViewAttachment = null;
                slicesModel = null;
                slicesFeed = null;
            }

            // Mirrors historyPanelAttachment immediately above, for the Slices panel's view, view-model and feed.
            var slicesPanelAttachment = new Attachment(() =>
            {
                slicesDetached = true;
                DetachSlicesPanel();
            });
            undo.Push(slicesPanelAttachment.Dispose);

            // Mirrors historyPanelAttachment immediately above, for propertiesViewAttachment/propertiesModel.
            // PropertiesPanelViewModel holds no external subscription of its own (unlike LayersPanelViewModel/
            // HistoryPanelViewModel), so there is nothing beyond the view attachment to dispose here.
            var propertiesPanelAttachment = new Attachment(() =>
            {
                propertiesDetached = true;
                propertiesViewAttachment?.Dispose();
                propertiesViewAttachment = null;
                propertiesModel = null;
            });
            undo.Push(propertiesPanelAttachment.Dispose);

            // What the host's menu shows beside a row, read when it builds and on every refresh: a panel row is
            // checked only while its panel is on screen, and Quick Mask while it is on.
            bool IsChecked(CommandId id) =>
                id switch
                {
                    CommandId.TogglePanelLayers => EditorFeatureMap.IsEnabled(id, features)
                        && IsTabShowing(PanelRegionView.LayersPanelId, panels.LayersGroup),
                    CommandId.TogglePanelHistory => EditorFeatureMap.IsEnabled(id, features)
                        && IsTabShowing(PanelRegionView.HistoryPanelId, panels.HistoryGroup),
                    CommandId.TogglePanelColor => IsPanelEnabledAndShowing(id, panels.ColorGroup),
                    CommandId.TogglePanelProperties => IsPanelEnabledAndShowing(id, panels.PropertiesGroup),
                    CommandId.TogglePanelAdjustments => IsPanelEnabledAndShowing(id, panels.AdjustmentsGroup),
                    CommandId.TogglePanelHistogram => IsPanelEnabledAndShowing(id, panels.HistogramGroup),
                    CommandId.TogglePanelSlices => IsPanelEnabledAndShowing(id, panels.SlicesGroup),
                    CommandId.ToolQuickMask => quickMaskToggle?.IsOn ?? false,
                    CommandId.ToggleSlices => EditorFeatureMap.IsEnabled(id, features)
                        && host.Settings.Current.View.SlicesVisible,
                    _ => false,
                };

            // The two Layer ▸ Layer Mask rows whose label follows the first selected layer's mask; null for
            // every row whose label never changes.
            string? CommandLabel(CommandId id) =>
                id switch
                {
                    CommandId.ToggleLayerMaskEnabled => FirstSelectedMaskRow() is { MaskEnabled: true }
                        ? "Disable Layer Mask"
                        : "Enable Layer Mask",
                    CommandId.ToggleLayerMaskLinked => FirstSelectedMaskRow() is { MaskLinked: true } ? "Unlink" : "Link",
                    _ => null,
                };

            Canvas = canvas;
            CanvasHost = canvasHost;
            Commands = commands;
            Status = editorStatus;
            StatusLine = statusLine;
            RulerTop = rulerTop;
            RulerLeft = rulerLeft;
            Rail = rail;
            Options = toolOptions;
            Panels = panels;
            IconStrip = iconStrip;
            Layouts = layouts;
            _applyLayout = PutLayoutOnScreen;
            _samplePaneWidth = SamplePaneWidth;
            Tools = tools;
            _quickMask = quickMaskToggle;
            SelectionCommands = selectionCommands;
            ClipboardCommands = clipboardCommands;
            _developCommands = developCommands;
            _developSessions = developSessions;
            Shortcuts = shortcuts;
            ColorPanelAttachment = colorPanelAttachment;
            _freeTransform = freeTransform;
            _inpaints = inpaints;
            _activeDocument = () => shown;
            _layersModel = () => layersModel;
            _targetLayer = TargetLayer;
            _propertiesModel = () => propertiesModel;
            _showActiveDocument = ShowActiveDocument;
            _refreshAvailability = RefreshAvailability;
            _isChecked = IsChecked;
            _commandLabel = CommandLabel;
            _isTextInputActive = isTextInputFocused;
            _hold = HoldOf;

            // Spec §7.5: the session's long operations, drawn in the overlay layer above the canvas. Off when the
            // host draws its own.
            var progressAttachment = OperationProgressOverlay.AttachTo(
                CanvasHost.Overlay,
                operations,
                session.DrawOperationProgress
            );
            undo.Push(progressAttachment.Dispose);

            // Spec §7.6: the context bar, floating under the selection in the overlay layer. Refreshed on whatever can
            // move or hide it: a frame changing the selection, a drag starting or ending, a pan or zoom, a resize, any
            // availability change, a settings write.
            var contextBar = new ContextBar(commands, features);
            var overlayLayout = CanvasHost.OverlayLayout;
            CanvasHost.Overlay.Add(contextBar.Root);

            void RefreshContextBar()
            {
                bool suppressed =
                    !host.Settings.Current.ShowContextBar
                    || ScreenMode == EditorScreenMode.CanvasOnly
                    || canvas.HasMouseCapture
                    // Not SuppressDocumentChrome: that turns on only after the engine's open completes and raises nothing.
                    || documents.Active?.ViewMode == DocumentViewMode.Develop
                    || !canvas.Visible
                    || (quickMaskToggle?.IsOn ?? false);
                var bounds = documents.Active?.Surface.Selection.SelectionBounds;
                var selection = bounds is { IsEmpty: false } found ? canvas.DocumentRectToLocal(found) : null;
                if (contextBar.Update(selection, canvas.Width, canvas.Height, suppressed) is { } at)
                    overlayLayout.SetPosition(contextBar.Root, left: at.X, top: at.Y);
                CanvasHost.Overlay.PerformLayout();
            }

            void OnContextBarTrigger(object? sender, EventArgs e) => RefreshContextBar();

            // Settings are written on any thread (IEditorSettingsStore.Changed), so the refresh is marshalled; only a
            // change to the bar's own switch posts, because every other write would queue a no-op on the UI thread.
            bool showContextBar = host.Settings.Current.ShowContextBar;

            void OnContextBarSettings(object? sender, EventArgs e)
            {
                bool now = host.Settings.Current.ShowContextBar;
                if (now == showContextBar)
                    return;
                showContextBar = now;
                postToUi(RefreshContextBar);
            }

            canvas.ChromeInvalidated += OnContextBarTrigger;
            canvas.ViewChanged += OnContextBarTrigger;
            AvailabilityChanged += OnContextBarTrigger;
            host.Settings.Changed += OnContextBarSettings;
            var contextBarAttachment = new Attachment(() =>
            {
                canvas.ChromeInvalidated -= OnContextBarTrigger;
                canvas.ViewChanged -= OnContextBarTrigger;
                AvailabilityChanged -= OnContextBarTrigger;
                host.Settings.Changed -= OnContextBarSettings;
                CanvasHost.Overlay.Remove(contextBar.Root);
            });
            undo.Push(contextBarAttachment.Dispose);
            _contextBar = contextBar;

            // Spec §8.1: the command search, a card at the top centre of the overlay. What it lists is collected each
            // time it opens, so it never offers what cannot run; a run goes to the front of the persisted recent list.
            var searchOverlay = CanvasHost.Overlay;
            var searchLayout = CanvasHost.OverlayLayout;
            var commandSearch = new CommandSearchView(
                () =>
                    CommandSearchModel.Collect(
                        new CommandSearchSources(
                            commands,
                            EditorMenus.Build(new EditorMenuSource(commands, _ => null, features, IsChecked, CommandLabel)),
                            shortcuts.Effective,
                            tools.Rail,
                            tools.Select,
                            adjustmentCoordinator is { } coordinator
                                ? (kind, preset) => coordinator.CreateAsync(kind, preset)
                                : null,
                            session.CommandTitles
                        )
                    ),
                () => host.Settings.Current.RecentCommands,
                key =>
                    host.Settings.Update(s => s with { RecentCommands = CommandSearchModel.PushRecent(s.RecentCommands, key) }),
                canvas.TakeFocus,
                (title, ex) => host.ReportError($"Couldn't finish {title}: {ex.Message}")
            );
            searchOverlay.Add(commandSearch.Root);

            // A host that docks Canvas rather than CanvasHost has no overlay on screen to show the card in.
            static bool IsInWindow(Control control)
            {
                for (var ancestor = control.Parent; ancestor is not null; ancestor = ancestor.Parent)
                    if (ancestor is Window)
                        return true;
                return false;
            }

            // Sized from the overlay, not the canvas: the canvas is hidden with no document open, and a hidden child
            // keeps its last arranged size (none before it is first shown), while the overlay always fills the host.
            void PlaceCommandSearch()
            {
                int gap = ThemeManager.Current.SpacingSm;
                int area = searchOverlay.Width;
                int width = Math.Max(0, Math.Min(EditorMetrics.SearchWidth, area - 2 * gap));
                commandSearch.Root.Width = width;
                searchLayout.SetPosition(commandSearch.Root, left: (area - width) / 2, top: gap);
            }

            // The host, not the canvas, reports the resize, so an open card follows a window resize with no document
            // open too: the hidden canvas is not arranged then.
            void OnCanvasHostResizedForSearch()
            {
                if (!commandSearch.IsOpen)
                    return;
                PlaceCommandSearch();
                searchOverlay.PerformLayout();
            }

            CanvasHost.Resized += OnCanvasHostResizedForSearch;
            commands.Register(
                CommandId.CommandSearch,
                () =>
                {
                    PlaceCommandSearch();
                    commandSearch.Open();
                    searchOverlay.PerformLayout();
                    return Task.CompletedTask;
                },
                () => IsInWindow(CanvasHost)
            );
            var commandSearchAttachment = new Attachment(() =>
            {
                CanvasHost.Resized -= OnCanvasHostResizedForSearch;
                commands.Unregister(CommandId.CommandSearch);
                // Hidden before the overlay removes it: removing the focused field raises its FocusLost, and an open
                // card's Close would hand the keyboard to the canvas, which is being torn down too.
                commandSearch.Root.Visible = false;
                searchOverlay.Remove(commandSearch.Root);
                // Disposed, not closed: Close hands the keyboard to the canvas, which is being torn down too.
                commandSearch.Dispose();
            });
            undo.Push(commandSearchAttachment.Dispose);
            CommandSearch = commandSearch;

            // PanelLayoutAttachment and ToolOptionsAttachment go FIRST because they are the ones that WRITE:
            // PanelLayoutAttachment samples the pane's extent into the panel-layout settings, so it has to run
            // while everything it reads is still whole; ToolOptionsAttachment has nothing to sample but writes
            // for the same reason it belongs at the same point. Every handle and registrar here is idempotent, so
            // the whole teardown is safe to run twice.
            _teardown = () =>
            {
                panelLayoutAttachment.Dispose();
                iconStripAttachment.Dispose();
                iconStrip.Dispose();
                layoutAttachment.Dispose();
                toolOptionsAttachment.Dispose();
                rail.Subscription.Dispose();
                railViewAttachment.Dispose();
                toolOptions.Attachment.Dispose();
                // Before Detach, and abandon rather than deactivate: a live text session holds a pinned
                // document revision, and the window closing is not a reason to commit words onto a picture
                // nobody is going to see saved. Every other controller's abandon IS its deactivate.
                tools.AbandonActiveGesture();
                tools.Dispose();
                selectionCommands.Detach();
                clipboardCommands.Detach();
                developCommands?.Detach();
                // After the ids, never before: releasing them first means no further view switch can reach the
                // coordinator while it is letting its open sessions go.
                developSessions?.Dispose();
                settingsAttachment.Dispose();
                editorFocusAttachment.Dispose();
                menuHistoryAttachment.Dispose();
                sliceAttachment.Dispose();
                summaryAttachment.Dispose();
                zoomFeedAttachment.Dispose();
                zoomCapsuleAttachment.Dispose();
                hintFeedAttachment.Dispose();
                statusLine.Attachment.Dispose();
                editorStatus.Dispose();
                layersPanelAttachment.Dispose();
                layerThumbnailSettingAttachment.Dispose();
                historyPanelAttachment.Dispose();
                propertiesPanelAttachment.Dispose();
                colorPanelAttachment.Dispose();
                adjustmentsPanelAttachment.Dispose();
                histogramPanelAttachment.Dispose();
                activeToolAttachment.Dispose();
                textSessionAttachment.Dispose();
                canvas.SelectionModes = null;
                canvas.ActiveTool = null;
                progressAttachment.Dispose();
                contextBarAttachment.Dispose();
                commandSearchAttachment.Dispose();
                ReleaseBrushPicker();
                imageCommands.Detach();
                commands.Unregister(CommandId.SwapColors);
                commands.Unregister(CommandId.ResetColors);
                session.Detach(this);
            };

            FaultBeforeAttachForTest?.Invoke(this);

            // Last, so a constructor that throws leaves the session without a half-built workspace.
            session.Attach(this);
        }
        catch
        {
            // What the teardown releases, less its tool-options settings writer: the host's settings and documents and the
            // session's tools and colours would otherwise keep the half-built workspace alive. A step that throws
            // must not replace the constructor's own exception.
            while (undo.TryPop(out var step))
            {
                try
                {
                    step();
                }
                catch (Exception) { }
            }
            throw;
        }
    }

    public ImageEditorSession Session { get; }

    /// <summary>The documents this workspace follows (D-MA9).</summary>
    public IEditorDocuments Documents { get; }

    public CanvasControl Canvas { get; }

    /// <summary>
    /// Keeps a CPU copy of the picture the canvas last showed, so an offscreen capture of the window
    /// (<c>Window.CaptureClient</c>, whose drawing context cannot hold the canvas's GPU bitmap) shows the picture
    /// instead of a bare checkerboard. Off by default; while on, it costs one frame of memory (about 8 MB at 1080p)
    /// and one copy per shown frame. Live painting is the same either way. Set it before the workspace is shown.
    /// </summary>
    public bool KeepPresentedFrameCopy
    {
        get => Canvas.KeepPresentedFrameCopy;
        set => Canvas.KeepPresentedFrameCopy = value;
    }

    /// <summary>
    /// True while the canvas holds a shown frame of the current frame size under <see cref="KeepPresentedFrameCopy"/>:
    /// a capture taken now shows the picture. A re-spec (a resize, a zoom, a panel sliding open) makes it false until a
    /// frame of the new size lands.
    /// </summary>
    public bool HasPresentedFrameCopy => Canvas.HasPresentedFrameCopy;

    /// <summary>
    /// The canvas inside a host with a floating layer above it (spec §5.6). The zoom capsule and the editor's other
    /// floating chrome live in its <see cref="CanvasHostView.Overlay"/>. <see cref="CreateView"/> docks this; a host
    /// that docks <see cref="Canvas"/> itself gets the canvas without the floating chrome.
    /// </summary>
    public CanvasHostView CanvasHost { get; }

    public RulerControl RulerTop { get; }

    public RulerControl RulerLeft { get; }

    public ToolRail Rail { get; }

    public ToolOptionsBar Options { get; }

    public PanelRegion Panels { get; }

    /// <summary>
    /// The panel column folded into icons (spec §5.3). A host that docks the parts itself docks this beside
    /// <see cref="Panels"/>; <see cref="ScreenMode"/> decides which of the two shows.
    /// </summary>
    public PanelIconStrip IconStrip { get; }

    /// <summary>How much chrome surrounds the canvas (spec §5.3). Setting it shows and hides the parts at once.</summary>
    public EditorScreenMode ScreenMode
    {
        get => _screenMode;
        set
        {
            if (_screenMode == value)
                return;
            _screenMode = value;
            ApplyChrome();
            ScreenModeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Whether the panels are hidden — the column or the strip, whichever <see cref="ScreenMode"/> shows (spec §5.3,
    /// Tab). Independent of the mode, so hiding and restoring them returns to the same mode.
    /// </summary>
    public bool PanelsHidden
    {
        get => _panelsHidden;
        set
        {
            if (_panelsHidden == value)
                return;
            _panelsHidden = value;
            ApplyChrome();
        }
    }

    /// <summary>The saved panel layouts (spec §5.4) over the host's settings.</summary>
    public LayoutLibrary Layouts { get; }

    /// <summary>Puts a layout on screen — order, collapse, tab, visibility, width and icon mode — and makes it active.</summary>
    public void ApplyLayout(string name)
    {
        // The outgoing layout takes the width the person dragged to before it is replaced.
        _samplePaneWidth();
        _applyLayout(name);
    }

    /// <summary>Saves the column and icon mode as they are under a new name, which becomes the active layout.</summary>
    public void SaveLayoutAs(string name)
    {
        _samplePaneWidth();
        Layouts.SaveCurrentAs(name, ScreenMode == EditorScreenMode.PanelsAsIcons);
        RefreshAvailability();
    }

    /// <summary>Puts a built-in back as it shipped; when it is the active one, its shipped arrangement goes on screen.</summary>
    public void ResetLayout(string name)
    {
        Layouts.Reset(name);
        if (Layouts.Active == name)
            _applyLayout(name);
    }

    /// <summary>Deletes one of the person's own layouts; deleting the active one puts Painting on screen.</summary>
    public void DeleteLayout(string name)
    {
        if (Layouts.Delete(name))
            _applyLayout(LayoutLibrary.Painting);
        else
            RefreshAvailability();
    }

    /// <summary>Raised after <see cref="ScreenMode"/> changes.</summary>
    public event EventHandler? ScreenModeChanged;

    private static EditorScreenMode NextScreenMode(EditorScreenMode mode) =>
        mode switch
        {
            EditorScreenMode.Standard => EditorScreenMode.PanelsAsIcons,
            EditorScreenMode.PanelsAsIcons => EditorScreenMode.CanvasOnly,
            _ => EditorScreenMode.Standard,
        };

    /// <summary>
    /// Shows the parts the mode and the panels toggle allow. The column is suppressed rather than merely hidden, so
    /// the view switches that recompute its visibility cannot bring it back; that same recompute raises the column
    /// change the strip's visibility follows. A flyout is closed whenever the strip goes away, which gives its panel
    /// back to the column.
    /// </summary>
    private void ApplyChrome()
    {
        bool canvasOnly = _screenMode == EditorScreenMode.CanvasOnly;
        bool panels = !canvasOnly && !_panelsHidden;
        bool icons = panels && _screenMode == EditorScreenMode.PanelsAsIcons;
        Rail.Root.Visible = !canvasOnly;
        Options.Root.Visible = !canvasOnly;
        if (!icons)
            IconStrip.Close();
        Panels.PaneSuppressed = !panels || icons;
        PanelRegionView.UpdatePaneVisibility(Panels);
        Session.Host.PerformLayout();
        RefreshAvailability();
    }

    public ToolManager Tools { get; }

    /// <summary>
    /// FR-SEL-08's toggle. A workspace without <see cref="EditorFeatures.QuickMask"/> has none and refuses the read.
    /// </summary>
    public QuickMaskToggle QuickMask =>
        _quickMask
        ?? throw new InvalidOperationException(
            "This workspace has no Quick Mask (EditorSessionOptions.Features lacks EditorFeatures.QuickMask)."
        );

    public SelectionCommandRegistrar SelectionCommands { get; }

    public ClipboardCommandRegistrar ClipboardCommands { get; }

    /// <summary>What a camera raw file pasted into a workspace that hides Develop reports (spec §3.4).</summary>
    public const string DevelopHiddenRawMessage = "Camera raw files need Develop, which this application does not show.";

    /// <summary>What this workspace offers beyond the baseline: its session's features.</summary>
    public EditorFeatures Features => Session.Features;

    /// <summary>The Develop commands. A workspace that hides Develop has none and refuses the read.</summary>
    public DevelopCommandRegistrar DevelopCommands => _developCommands ?? throw DevelopHidden();

    /// <summary>The develop sessions of this workspace's documents. A workspace that hides Develop has none.</summary>
    public DevelopSessionCoordinator DevelopSessions => _developSessions ?? throw DevelopHidden();

    private static InvalidOperationException DevelopHidden() =>
        new("This workspace does not show Develop (EditorSessionOptions.Features lacks EditorFeatures.Develop).");

    public ShortcutManager Shortcuts { get; }

    /// <summary>
    /// The command search (spec §8.1), opened by <see cref="CommandId.CommandSearch"/> (Ctrl+F by default) over
    /// <see cref="CanvasHost"/>'s overlay.
    /// </summary>
    public CommandSearchView CommandSearch { get; }

    public IDisposable ColorPanelAttachment { get; }

    /// <summary>
    /// This workspace's dispatcher: its commands, and the host's, are registered here, and a host routes its
    /// menus and keys for this workspace to it (spec §3.3, editor spec D-ED4).
    /// </summary>
    public CommandDispatcher Commands { get; }

    /// <summary>What this workspace has to say on the host's status line; a host shows the active workspace's.</summary>
    public EditorStatus Status { get; }

    /// <summary>
    /// The editor's own status line over <see cref="Status"/>: the held-key chips and the hint. <see cref="CreateView"/>
    /// docks it; a host that docks the parts itself may dock it too, or mirror <see cref="Status"/> instead.
    /// </summary>
    public StatusLine StatusLine { get; }

    /// <summary>What the Export dialog reads in place of a size estimate inside Develop (D134).</summary>
    public const string SizeEstimatedAfterExport = "Size estimated after export";

    /// <summary>
    /// File ▸ Export As… over this workspace's active document. Builds a fresh ExportAsViewModel at the moment
    /// the command runs, never at construction — the active document can (and normally does) change between
    /// the two. initialColorMode/initialMetadata are seeded from the host's settings ONCE, when the view-model
    /// is built, per ExportAsViewModel's own remarks: seeding on every preference change instead would let an
    /// edit made on the Preferences ▸ Export page rewrite the choice on an export dialog a person already has
    /// open. With nothing open it does nothing.
    /// </summary>
    public async Task ShowExportDialogAsync(CancellationToken ct = default)
    {
        if (Documents.Active is not { } workspace)
            return;

        var host = Session.Host;
        var surface = workspace.Surface;
        long canvasPixels = surface.CanvasSize.Width * (long)surface.CanvasSize.Height;
        var exportDefaults = host.Settings.Current.ExportDefaults;
        // Inside Develop the export writes what Develop shows, baked when it runs, so there is nothing to estimate before (D134).
        var developed = _developSessions?.DevelopedValue(workspace);
        IExportPort export = developed is { } value
            ? new DevelopedExportPort(surface.Export, value.Parameters, value.Crop, Session.Operations, host.ReportError)
            : surface.Export;
        var vm = new ExportAsViewModel(
            export,
            canvasPixels,
            initialColorMode: exportDefaults.ColorMode,
            initialMetadata: exportDefaults.Metadata,
            // A fresh store per dialog open, same as the view-model itself: ExportPresetStore's own
            // remarks say constructing one never touches the filesystem, so this costs nothing when
            // Export As is never opened, and Load()/Save() both go through the one export-presets.json
            // path the application name gives its default constructor argument, which is what makes a
            // saved preset survive an app restart.
            presetStore: new ExportPresetStore(),
            fixedEstimateText: developed is null ? null : SizeEstimatedAfterExport
        );

        // The document's own base name, not ExportAsDialog's placeholder "export" (its own
        // DefaultFileName remarks) — exporting photo.jpg should suggest photo.png, not export.png.
        // The extension and filter both come from vm.SelectedOption at the moment the picker actually
        // opens, which tracks whatever format the person has chosen in the dialog by then, not the
        // format the dialog started with.
        string baseName = ExportBaseName(workspace);
        Task<string?> PickExportPath(string? _, CancellationToken pickCt) =>
            host.PickExportPath(
                Path.ChangeExtension(baseName, vm.SelectedOption.Extension),
                ExportFilterFor(vm.SelectedOption),
                pickCt
            );

        await ExportAsDialog
            .ShowAsync(host.DialogHost(), vm, PickExportPath, host.ReportError, Session.Operations, ct)
            .ConfigureAwait(true);
    }

    /// <summary>
    /// The name Export As… suggests for <paramref name="workspace"/>, before the chosen format's
    /// extension is appended: the file name it was opened from, or its display title (already
    /// "Untitled-N" for a document with no path) when it has none.
    /// </summary>
    private static string ExportBaseName(EditorDocument workspace) =>
        Path.GetFileNameWithoutExtension(workspace.FilePath ?? workspace.DisplayTitle);

    /// <summary>
    /// <paramref name="control"/>'s position in <paramref name="ancestor"/>'s coordinates: its own offset plus every
    /// parent's below <paramref name="ancestor"/>. With a null or unrelated ancestor it is the offset up to the root.
    /// </summary>
    private static (double X, double Y) OffsetWithin(Control control, Control? ancestor)
    {
        double x = 0;
        double y = 0;
        for (Control? node = control; node is not null && !ReferenceEquals(node, ancestor); node = node.Parent)
        {
            x += node.X;
            y += node.Y;
        }
        return (x, y);
    }

    /// <summary>
    /// The Export As… picker's filter, built from the format the person chose rather than reused from
    /// Save's own .dfp-only <c>SaveFilter</c> — Export reaches the flat formats, and a browser filtered to
    /// <c>*.dfp</c> would hide every one of them from view and mislabel the picker as a project save.
    /// </summary>
    private static string ExportFilterFor(ExportFormatOption option) =>
        $"{option.Label} (*{option.Extension})|*{option.Extension}";

    /// <summary>
    /// The document on the canvas. The host sets it whenever its own active document changes; setting the
    /// document already shown does nothing.
    /// </summary>
    public EditorDocument? ActiveDocument
    {
        get => _activeDocument();
        set => _showActiveDocument(value);
    }

    /// <summary>
    /// The selected slices of the active document: view state, so setting it writes no history. Setting it replaces
    /// the selection and nothing else; ids the document does not hold are dropped at its next slice change. Cleared
    /// when the active document changes.
    /// </summary>
    public ImmutableHashSet<SliceId> SliceSelection
    {
        get => _sliceSelection.Selected;
        set => _sliceSelection.Set(value);
    }

    /// <summary>Raised when <see cref="SliceSelection"/> changes, from the canvas, the panel or a setter.</summary>
    public event EventHandler? SliceSelectionChanged;

    /// <summary>Starts renaming a slice; the Slice tool calls it after a draw. Null until the Slices panel binds it.</summary>
    internal Action<SliceId>? BeginSliceRename { get; set; }

    /// <summary>
    /// The Slices panel's actions and text seams. Always present: actions a host adds before a document opens, or with
    /// the Slices feature off, are kept, and the seams read as an unbound panel until a panel is attached.
    /// </summary>
    public SlicesPanelActions SlicesPanel { get; } = new();

    /// <summary>Fits the canvas on <paramref name="id"/>'s bounds in the active document; an unknown id does nothing.</summary>
    public void ZoomToSlice(SliceId id)
    {
        if (ActiveDocument?.Surface.Slices.FirstOrDefault(s => s.Id == id) is { } slice)
            Canvas.ZoomToRect(slice.Bounds);
    }

    /// <summary>Pans the canvas, at its zoom, to bring <paramref name="id"/>'s bounds into view; an unknown id does nothing.</summary>
    public void RevealSlice(SliceId id)
    {
        if (ActiveDocument?.Surface.Slices.FirstOrDefault(s => s.Id == id) is { } slice)
            Canvas.RevealRect(slice.Bounds);
    }

    /// <summary>
    /// The Layers panel's target layer, the one the tools read through <c>ToolContext.GetTargetLayer</c>: the one
    /// selected layer, else null (no document, no selection, or several layers selected).
    /// </summary>
    public LayerId? ActiveLayerId => _targetLayer();

    /// <summary>The active document's layers view-model, which exists with or without the Layers panel.</summary>
    internal LayersPanelViewModel? LayersModelForTest => _layersModel();

    /// <summary>The active document's Properties view-model, which exists while adjustment layers are on.</summary>
    internal PropertiesPanelViewModel? PropertiesModelForTest => _propertiesModel();

    /// <summary>The Adjustments panel's last preset apply, through the selection it makes; needs adjustment layers on.</summary>
    internal Task AdjustmentPresetApplyForTest => AdjustmentsPanelView.PresetApplyForTest(_adjustmentsPanelAttachment);

    /// <summary>The context bar this workspace floats under a selection (spec §7.6).</summary>
    internal ContextBar ContextBarForTest => _contextBar;

    /// <summary>
    /// Raised wherever a command's availability, a mask row's label or a checkmark may have moved; a host
    /// re-reads its menu through <see cref="Commands"/>, <see cref="CommandLabel"/> and
    /// <see cref="IsChecked"/>.
    /// </summary>
    public event EventHandler? AvailabilityChanged;

    /// <summary>What holds <paramref name="document"/> now (spec §3.1), read from Develop's sessions, the live transform and
    /// the type tool, never stored.</summary>
    public DocumentHold Hold(EditorDocument? document) => _hold(document);

    /// <summary>
    /// Raised on every edge of a hold: a Develop session opening, closing or baking, a transform starting or ending, a text
    /// edit starting or ending, and the active document changing.
    /// </summary>
    public event Action? HoldChanged;

    /// <summary>Raises <see cref="AvailabilityChanged"/> and refreshes the rail's Quick Mask button.</summary>
    public void RefreshAvailability() => _refreshAvailability();

    public bool IsChecked(CommandId id) => _isChecked(id);

    public string? CommandLabel(CommandId id) => _commandLabel(id);

    /// <summary>
    /// Offers a key to the editor (editor spec D-ED5, §9.2): true when a binding ran. The host routes every
    /// window key here; the editor never hooks a window itself. While the command search is open it answers Up, Down,
    /// Enter and Escape first.
    /// </summary>
    public bool TryHandleKey(KeyChord chord) => CommandSearch.HandleKey(chord) || Shortcuts.Process(chord);

    /// <summary>Whether the focused control or the active tool is taking typed characters right now.</summary>
    public bool IsTextInputActive => _isTextInputActive();

    public int DispatchCount => Shortcuts.DispatchCount;

    /// <summary>Stops the editor dispatching chords until the handle is disposed, so one can be captured.</summary>
    public IDisposable SuspendShortcuts() => Shortcuts.SuspendForCapture();

    public bool IsTransformLive => _freeTransform?.IsActive ?? false;

    /// <summary>Cancels a live Free Transform, restoring the committed revision.</summary>
    public void EndLiveTransform() => _freeTransform?.Deactivate();

    /// <summary>
    /// What a host awaits before it leaves <paramref name="document"/> — a tab switch, a close, a quit, an open —
    /// and what Image ▸ Develop runs first (spec §3.3): a live text edit or Free Transform on that document is
    /// committed while it is still the one on screen. False, with the reason on the status line, when the commit
    /// fails; true at once when nothing holds it. Develop is not released here.
    /// </summary>
    public async Task<bool> TryReleaseHoldAsync(EditorDocument document, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ct.ThrowIfCancellationRequested();
        // Only the document on screen can hold a gesture: a switch abandons the outgoing one's.
        if (!ReferenceEquals(document, ActiveDocument))
            return true;
        if (_freeTransform is { IsActive: true } transform)
            return await transform.CommitLiveAsync().ConfigureAwait(true);
        if (Tools.Active is TypeToolController { LiveSession: not null } type)
            return await type.CommitLiveAsync().ConfigureAwait(true);
        return true;
    }

    /// <summary>
    /// What a host awaits before closing a document: a running content-aware fill or spot heal releases its
    /// pinned revision.
    /// </summary>
    public Task ReleaseDocumentAsync(EditorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return _inpaints?.CancelAndWaitAsync(document.Surface.Id) ?? Task.CompletedTask;
    }

    /// <summary>
    /// The workspace's parts composed into one control, for a host that docks nothing itself (editor spec
    /// §9.3). Built once. A host that docks the parts beside its own chrome, as darkfoto does, never calls it.
    /// </summary>
    public ContainerControl CreateView()
    {
        if (_view is not null)
            return _view;

        var dock = new DockLayout();
        var view = new Panel { Layout = dock };

        // Each dock position is registered before its add, in darkfoto's order: DockLayout arranges in
        // child order, and a control docked after the Fill child has joined never narrows it.
        void Dock(Control part, DockPosition position)
        {
            dock.SetDockPosition(part, position);
            view.Add(part);
        }

        Dock(Options.Root, DockPosition.Top);
        // Spec §7.5: the running operation at the status line's right end, with its 120 px bar and Cancel.
        if (Session.DrawOperationProgress)
        {
            _statusProgress = new OperationProgressStatusCell(Session.Operations);
            StatusLine.Root.Add(_statusProgress);
        }

        Dock(StatusLine.Root, DockPosition.Bottom);
        Dock(Panels.Pane, DockPosition.Right);
        // Docked after the column, so it sits between the canvas and the column; only one of the two shows.
        Dock(IconStrip.Root, DockPosition.Right);
        Dock(Rail.Root, DockPosition.Left);
        Dock(RulerLeft, DockPosition.Left);
        Dock(RulerTop, DockPosition.Top);
        Dock(CanvasHost, DockPosition.Fill);
        _view = view;
        return view;
    }

    public void Dispose()
    {
        _teardown();
        // Built lazily by CreateView, after the constructor assembled _teardown, so it is released here instead.
        _statusProgress?.Detach();
    }

    /// <summary>Runs at the end of construction, on this thread only, so a test can make the constructor throw late.</summary>
    [ThreadStatic]
    internal static Action<ImageEditorWorkspace>? FaultBeforeAttachForTest;

    /// <summary>
    /// Undoes one subscription. Every handle in this type is one of these, so disposing twice is harmless.
    /// </summary>
    private sealed class Attachment(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }

    /// <summary>
    /// Forwards to whatever document is active at CALL time rather than a document captured up front.
    /// AdjustmentCoordinator is constructed once, before any document may even exist, and the active
    /// document changes many times over the window's life — a port captured at construction would be
    /// exactly the failure v0.7a's aac09e9 fixed for saving (a coordinator holding a closed document's
    /// port). Resolving lazily through a Func is the same idea the host's SaveCoordinator's
    /// getActive()/getById() already apply, shaped for a port instead of a document id.
    /// </summary>
    private sealed class ActiveDocumentEditPort(Func<ILayerEditPort?> resolve) : ILayerEditPort
    {
        public Task<CommandResult> ExecuteAsync(DocumentCommand command, CancellationToken ct = default) =>
            resolve() is { } port
                ? port.ExecuteAsync(command, ct)
                : Task.FromResult(CommandResult.Fail(new CommandFailure("NoActiveDocument", "Open a picture first.")));

        public IDisposable BeginHistoryGroup(string displayName) =>
            resolve()?.BeginHistoryGroup(displayName) ?? NoOpGroup.Instance;

        private sealed class NoOpGroup : IDisposable
        {
            public static readonly NoOpGroup Instance = new();

            public void Dispose() { }
        }
    }
}
