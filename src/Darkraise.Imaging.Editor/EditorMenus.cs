using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The editor's menus (spec §3.5, D-MA4, D-MA11): Edit, Image, Layer, Select and View, and the Panels group, built
/// from a workspace's commands and its features. A host splices them into its own bar beside its File, Window
/// and Help, and refreshes them through <see cref="Refresh"/> whenever the workspace raises
/// <see cref="ImageEditorWorkspace.AvailabilityChanged"/>.
/// </summary>
public static class EditorMenus
{
    /// <summary>The text of the Panels group, the last menu <see cref="Build(EditorMenuSource)"/> returns when a panel is enabled.</summary>
    public const string PanelsMenuText = "Panels";

    // The rows whose text follows live state (the first selected layer's mask). Refresh rewrites their text;
    // every other row's text is fixed, so a text that differs there means the two trees no longer line up.
    private static readonly CommandId[] LiveLabels = [CommandId.ToggleLayerMaskEnabled, CommandId.ToggleLayerMaskLinked];

    /// <summary>The menus over <paramref name="workspace"/>, with the chord text <paramref name="shortcutText"/> gives.</summary>
    public static ImmutableArray<EditorMenuItem> Build(ImageEditorWorkspace workspace, Func<CommandId, string?> shortcutText)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(shortcutText);
        return Build(
            new EditorMenuSource(
                workspace.Commands,
                shortcutText,
                workspace.Features,
                workspace.IsChecked,
                workspace.CommandLabel
            )
        );
    }

    /// <summary>
    /// The menus over <paramref name="source"/>: only the rows its features enable, and only the menus and
    /// submenus that keep a row. No separator leads or ends a menu, and none follows another. A row bound to a
    /// command nothing registered — a host command such as Edit ▸ Preferences… before the host registers it — is
    /// present and disabled.
    /// </summary>
    public static ImmutableArray<EditorMenuItem> Build(EditorMenuSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        EditorMenuItem? Bound(string text, CommandId command) =>
            EditorFeatureMap.IsEnabled(command, source.Features)
                ? new EditorMenuItem(
                    source.CommandLabel?.Invoke(command) ?? text,
                    command,
                    source.ShortcutText(command),
                    source.Commands.CanExecute(command),
                    source.IsChecked?.Invoke(command) ?? false,
                    IsSeparator: false,
                    Children: []
                )
                : null;

        static EditorMenuItem? Menu(string text, params EditorMenuItem?[] rows)
        {
            var children = Tidy(rows);
            return children.IsEmpty ? null : new EditorMenuItem(text, null, null, true, false, false, children);
        }

        var separator = EditorMenuItem.Separator();

        var edit = Menu(
            "Edit",
            Bound("Undo", CommandId.Undo),
            Bound("Redo", CommandId.Redo),
            separator,
            Bound("Cut", CommandId.Cut),
            Bound("Copy", CommandId.Copy),
            Bound("Copy Merged", CommandId.CopyMerged),
            Bound("Paste", CommandId.Paste),
            separator,
            Bound("Fill…", CommandId.Fill),
            separator,
            Bound("Free Transform", CommandId.FreeTransform),
            Bound("Distort", CommandId.Distort),
            Bound("Perspective", CommandId.Perspective),
            separator,
            Bound("Preferences…", CommandId.Preferences)
        );

        var image = Menu(
            "Image",
            Bound("Image Size…", CommandId.ImageSize),
            Bound("Canvas Size…", CommandId.CanvasSize),
            Bound("Crop", CommandId.Crop),
            Bound("Develop", CommandId.EnterDevelop),
            Bound("Edit in Editor", CommandId.CommitDevelop),
            Bound("Reveal All", CommandId.RevealAll),
            separator,
            Bound("Rotate Canvas 90° CW", CommandId.RotateCanvas90Cw),
            Bound("Rotate Canvas 90° CCW", CommandId.RotateCanvas90Ccw),
            Bound("Rotate Canvas 180°", CommandId.RotateCanvas180),
            Bound("Rotate Canvas Arbitrary…", CommandId.RotateCanvasArbitrary),
            separator,
            Bound("Flip Canvas Horizontal", CommandId.FlipCanvasHorizontal),
            Bound("Flip Canvas Vertical", CommandId.FlipCanvasVertical)
        );

        var layer = Menu(
            "Layer",
            Bound("New Layer", CommandId.NewLayer),
            Menu(
                "New Adjustment Layer",
                Bound("Curves", CommandId.NewAdjustmentCurves),
                Bound("Levels", CommandId.NewAdjustmentLevels),
                Bound("Hue/Saturation", CommandId.NewAdjustmentHueSaturation),
                Bound("Brightness/Contrast", CommandId.NewAdjustmentBrightnessContrast),
                Bound("Exposure", CommandId.NewAdjustmentExposure),
                Bound("Vibrance", CommandId.NewAdjustmentVibrance),
                Bound("Color Balance", CommandId.NewAdjustmentColorBalance),
                Bound("Black & White", CommandId.NewAdjustmentBlackAndWhite),
                Bound("Invert", CommandId.NewAdjustmentInvert)
            ),
            Bound("Duplicate Layer", CommandId.DuplicateLayer),
            Bound("Delete Layer", CommandId.DeleteLayer),
            separator,
            Bound("Clip to Layer Below", CommandId.ClipToBelow),
            separator,
            Menu(
                "Transform",
                Bound("Rotate Layer 90° CW", CommandId.RotateLayer90Cw),
                Bound("Rotate Layer 90° CCW", CommandId.RotateLayer90Ccw),
                Bound("Rotate Layer 180°", CommandId.RotateLayer180),
                separator,
                Bound("Flip Layer Horizontal", CommandId.FlipLayerHorizontal),
                Bound("Flip Layer Vertical", CommandId.FlipLayerVertical)
            ),
            separator,
            Menu(
                "Layer Mask",
                Bound("Reveal All", CommandId.AddLayerMaskRevealAll),
                Bound("Hide All", CommandId.AddLayerMaskHideAll),
                Bound("From Selection", CommandId.AddLayerMaskFromSelection),
                separator,
                Bound("Delete", CommandId.DeleteLayerMask),
                Bound("Apply", CommandId.ApplyLayerMask),
                separator,
                // The text given here is the one shown with no masked layer selected; the workspace's
                // CommandLabel replaces it from the first selected row's mask state.
                Bound("Enable Layer Mask", CommandId.ToggleLayerMaskEnabled),
                Bound("Link", CommandId.ToggleLayerMaskLinked)
            ),
            separator,
            Bound("Group Layers", CommandId.GroupLayers),
            Bound("Ungroup Layers", CommandId.UngroupLayers),
            Bound("Merge Down", CommandId.MergeDown),
            Bound("Merge Visible", CommandId.MergeVisible),
            Bound("Flatten Image", CommandId.Flatten),
            separator,
            Bound("Rasterize Layer", CommandId.Rasterize)
        );

        var select = Menu(
            "Select",
            Bound("All", CommandId.SelectAll),
            Bound("Deselect", CommandId.Deselect),
            Bound("Reselect", CommandId.ReselectLast),
            Bound("Inverse", CommandId.InvertSelection),
            separator,
            Menu(
                "Modify",
                Bound("Feather…", CommandId.FeatherSelection),
                Bound("Expand…", CommandId.ExpandSelection),
                Bound("Contract…", CommandId.ContractSelection),
                Bound("Border…", CommandId.BorderSelection),
                Bound("Smooth…", CommandId.SmoothSelection)
            ),
            separator,
            Bound("Edit in Quick Mask Mode", CommandId.ToolQuickMask)
        );

        var view = Menu(
            "View",
            Bound("Zoom In", CommandId.ZoomIn),
            Bound("Zoom Out", CommandId.ZoomOut),
            Bound("Fit on Screen", CommandId.ZoomFit),
            Bound("Actual Pixels", CommandId.ZoomActual),
            separator,
            Bound("Extras", CommandId.ToggleExtras),
            Bound("Rulers", CommandId.ToggleRulers),
            Bound("Guides", CommandId.ToggleGuides),
            Bound("Grid", CommandId.ToggleGrid),
            Bound("Slices", CommandId.ToggleSlices)
        );

        // D-MA11: the panel show/hide rows, a group of their own so each host places them where it keeps
        // window rows. A row is checked only while its panel is on screen (the workspace's IsChecked).
        var panels = Menu(
            PanelsMenuText,
            Bound("Histogram", CommandId.TogglePanelHistogram),
            Bound("Slices", CommandId.TogglePanelSlices),
            Bound("Layers", CommandId.TogglePanelLayers),
            Bound("History", CommandId.TogglePanelHistory),
            Bound("Color", CommandId.TogglePanelColor),
            Bound("Properties", CommandId.TogglePanelProperties),
            Bound("Adjustments", CommandId.TogglePanelAdjustments)
        );

        return Tidy([edit, image, layer, select, view, panels]);
    }

    /// <summary>Drops the rows a feature set leaves out, then every separator that leads, ends or follows another.</summary>
    private static ImmutableArray<EditorMenuItem> Tidy(EditorMenuItem?[] rows)
    {
        var kept = ImmutableArray.CreateBuilder<EditorMenuItem>(rows.Length);
        foreach (var row in rows)
        {
            if (row is null)
                continue;
            if (row.IsSeparator && (kept.Count == 0 || kept[^1].IsSeparator))
                continue;
            kept.Add(row);
        }
        if (kept.Count > 0 && kept[^1].IsSeparator)
            kept.RemoveAt(kept.Count - 1);
        return kept.ToImmutable();
    }

    /// <summary>
    /// Builds the framework control for <paramref name="row"/> and its children. A row whose command the
    /// dispatcher does not hold gets no command; <see cref="Refresh"/> binds it on the first refresh that sees
    /// the command registered.
    /// </summary>
    public static MenuItem Project(EditorMenuItem row, CommandDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (row.IsSeparator)
            return MenuItem.Separator();

        var item = new MenuItem
        {
            Text = row.Text,
            ShortcutText = row.ShortcutText,
            IsEnabled = row.IsEnabled,
            Icon = row.IsChecked ? IconKind.Check : null,
            Command =
                row.Command is { } id && dispatcher.IsRegistered(id)
                    ? new RelayCommand(() => _ = dispatcher.InvokeAsync(id))
                    : null,
        };
        foreach (var child in row.Children)
            item.Children.Add(Project(child, dispatcher));
        return item;
    }

    /// <summary>
    /// Copies a freshly built tree's volatile state — enabled, checked, a live label and a command registered
    /// since the build — onto controls <see cref="Project"/> built from an earlier tree. Nothing structural
    /// changes: no row is added, removed or reordered, so an open dropdown and the keyboard focus survive.
    /// </summary>
    public static void Refresh(ImmutableArray<EditorMenuItem> rows, List<MenuItem> items, CommandDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(dispatcher);

        // Walked in parallel by index because both trees come from the same deterministic builder. A text
        // that differs on a fixed-label row means the walk has desynchronised, and skipping is the safe
        // failure: a stale enabled flag the next refresh repairs, never a command bound off the wrong row,
        // which no later refresh would revisit.
        int shared = Math.Min(rows.Length, items.Count);
        for (int i = 0; i < shared; i++)
        {
            var row = rows[i];
            var item = items[i];
            if (row.IsSeparator != item.IsSeparator)
                continue;
            bool liveLabel = row.Command is { } labelled && Array.IndexOf(LiveLabels, labelled) >= 0;
            if (row.Text != item.Text && !liveLabel)
                continue;
            item.Text = row.Text;
            item.IsEnabled = row.IsEnabled;
            item.Icon = row.IsChecked ? IconKind.Check : null;
            if (item.Command is null && row.Command is { } id && dispatcher.IsRegistered(id))
                item.Command = new RelayCommand(() => _ = dispatcher.InvokeAsync(id));
            Refresh(row.Children, item.Children, dispatcher);
        }
    }
}
