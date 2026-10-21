using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The Adjustments panel (v0.7b): a three-column grid of glyph tiles (spec §6.4), one per FR-DOC-06 tier-1 adjustment kind
/// (<see cref="AdjustmentDefaults.Tier1"/>). Each tile's <see cref="Button.Command"/> invokes that
/// kind's <see cref="CommandId"/> through the SAME <see cref="CommandDispatcher"/> the Layer menu's own
/// row binds (<see cref="AdjustmentCoordinator.CommandFor"/>).
///
/// <para>This panel holds no creation logic of its own. A tile invokes its kind's command id; a preset goes
/// through <see cref="AdjustmentPresetActions.Apply"/>, which the workspace binds to
/// <see cref="AdjustmentCoordinator.CreateAsync(AdjustmentKind, AdjustmentPreset, CancellationToken)"/>, the
/// same placement and selection the command uses, so creation still has one implementation and nothing here
/// decides placement or selection.</para>
/// </summary>
public static class AdjustmentsPanelView
{
    /// <summary>
    /// Builds the panel and adds it to <paramref name="host"/>. With <paramref name="presets"/>, a right-click
    /// or a long press on a tile shows that kind's presets under the grid (spec §6.4); without it the tiles
    /// only invoke their command ids, as before.
    /// </summary>
    public static IDisposable Attach(Panel host, CommandDispatcher dispatcher, AdjustmentPresetActions? presets = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(dispatcher);
        return new Attachment(host, dispatcher, presets);
    }

    /// <summary>How long a press must be held to open a tile's presets (spec §6.4, the rail's 400 ms).</summary>
    internal const int LongPressMs = 400;

    /// <summary>The tiles in <see cref="AdjustmentDefaults.Tier1"/> order, for tests.</summary>
    internal static IReadOnlyList<Button> ButtonsForTest(Panel host) =>
        Descendants<UniformGrid>(host).SelectMany(grid => grid.Children).OfType<Button>().ToArray();

    internal static AdjustmentTile TileForTest(Panel host, AdjustmentKind kind) =>
        Descendants<AdjustmentTile>(host).Single(t => t.Name == kind.ToString());

    internal static IReadOnlyList<PresetThumbnailTile> PresetTilesForTest(Panel host) =>
        [.. Descendants<PresetThumbnailTile>(host)];

    internal static bool PresetRowVisibleForTest(Panel host) =>
        Descendants<WrapPanel>(host).Single(w => w.Name == PresetRowName).Visible;

    internal static Task PresetLoadForTest(IDisposable attachment) => ((Attachment)attachment).Loading;

    internal static Task PresetApplyForTest(IDisposable attachment) => ((Attachment)attachment).Applying;

    internal static IReadOnlyList<Tooltip> TooltipsForTest(IDisposable attachment) => ((Attachment)attachment).Tooltips;

    internal static IReadOnlyList<Tooltip> PresetTooltipsForTest(IDisposable attachment) =>
        ((Attachment)attachment).PresetTooltips;

    private const string PresetRowName = "PresetRow";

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

    /// <summary>
    /// A kind's tile that also reports a right-click and a held press. The long press runs on frame ticks
    /// rather than a timer, so it needs no thread and stops the moment the press ends.
    /// <para>Re-implements <see cref="IFrameTickable"/>, which on <see cref="Button"/> drives only the
    /// <see cref="Button.IsBusy"/> spinner; a tile is never busy, so nothing is lost.</para>
    /// </summary>
    internal sealed class AdjustmentTile : Button, IFrameTickable
    {
        private float _heldMs;
        private bool _pressing;
        private bool _longPressed;

        public event Action? RightClicked;

        public event Action? LongPressed;

        internal BoxStyle StyleForTest() => ComputeBoxStyle();

        internal void PressForTest() => OnMouseDown(MouseButton.Left, 0, 0);

        internal void ReleaseForTest() => OnMouseUp(MouseButton.Left, 0, 0);

        internal void ReleaseOutsideForTest() => MouseUpForTest(MouseButton.Left, 0, 0, landedOutside: true);

        internal void RightClickForTest() => OnMouseUp(MouseButton.Right, 0, 0);

        internal void RightReleaseOutsideForTest() => MouseUpForTest(MouseButton.Right, 0, 0, landedOutside: true);

        internal void ClickForTest() => OnClick();

        internal void CaptureLostForTest() => OnMouseCaptureLost();

        internal void AdvancePressForTest(float ms) => ((IFrameTickable)this).OnFrameTick(ms);

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            if (button != MouseButton.Left)
                return;
            _heldMs = 0;
            _pressing = true;
            _longPressed = false;
            StartFrameTicks();
        }

        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (button == MouseButton.Right)
            {
                if (!ReleaseLandedOutside)
                    RightClicked?.Invoke();
            }
            else if (button == MouseButton.Left)
            {
                EndPress();
                // A release off the tile delivers no click to consume the long press's latch, which would then eat
                // the tile's next Enter or Space.
                if (ReleaseLandedOutside)
                    _longPressed = false;
            }
        }

        protected override void OnMouseCaptureLost()
        {
            base.OnMouseCaptureLost();
            EndPress();
        }

        // The release after a long press still arrives as a click; it opened the presets, so it must not
        // also create the layer.
        protected override void OnClick()
        {
            if (_longPressed)
            {
                _longPressed = false;
                return;
            }
            base.OnClick();
        }

        void IFrameTickable.OnFrameTick(float deltaMs)
        {
            if (!_pressing)
                return;
            _heldMs += deltaMs;
            if (_heldMs < LongPressMs)
                return;
            EndPress();
            _longPressed = true;
            LongPressed?.Invoke();
        }

        private void EndPress()
        {
            _pressing = false;
            StopFrameTicks();
        }
    }

    /// <summary>
    /// A tile's label: the kind's own name, shortened where a third of the narrowest column cannot hold it. The
    /// tooltip carries the full name.
    /// </summary>
    internal static string TileLabelFor(AdjustmentKind kind) =>
        kind switch
        {
            AdjustmentKind.HueSaturation => "Hue/Sat",
            AdjustmentKind.BrightnessContrast => "Brightness",
            AdjustmentKind.ColorBalance => "Balance",
            AdjustmentKind.BlackAndWhite => "B&W",
            _ => AdjustmentDefaults.NameFor(kind),
        };

    private sealed class Attachment : IDisposable
    {
        private readonly Panel _host;
        private readonly EscapableColumn _column;
        private readonly UniformGrid _grid;
        private readonly List<Tooltip> _tooltips = [];
        private readonly List<Tooltip> _presetTooltips = [];
        private readonly AdjustmentPresetActions? _presets;
        private readonly WrapPanel _presetRow;
        private AdjustmentTile? _opener;
        private readonly List<Action> _unhook = [];
        private CancellationTokenSource? _loadCts;
        private bool _disposed;

        public Attachment(Panel host, CommandDispatcher dispatcher, AdjustmentPresetActions? presets)
        {
            _presets = presets;
            _host = host;

            _grid = new UniformGrid
            {
                Columns = 3,
                HSpacing = ThemeManager.Current.SpacingXs,
                VSpacing = ThemeManager.Current.SpacingXs,
            };

            foreach (var kind in AdjustmentDefaults.Tier1)
            {
                var commandId = AdjustmentCoordinator.CommandFor(kind);
                var tile = new AdjustmentTile
                {
                    Name = kind.ToString(),
                    Text = TileLabelFor(kind),
                    CustomIcon = EditorGlyphs.For(kind),
                    IconPosition = Button.IconPlacement.Above,
                    IconSize = EditorMetrics.Glyph,
                    Variant = ButtonVariant.Secondary,
                    Size = ButtonSize.Sm,
                    Height = EditorMetrics.AdjustmentTileHeight,
                    Command = new RelayCommand(() => _ = dispatcher.InvokeAsync(commandId)),
                };
                _tooltips.Add(new Tooltip { Target = tile, Text = AdjustmentDefaults.NameFor(kind) });
                _grid.Add(tile);
                HookPresets(tile, kind);
            }

            // One vertical stack holds the grid and the preset row, so the row opens under the tiles in any host: the
            // workspace's host is a Panel without a layout, which would fill both children into one rectangle.
            _column = new EscapableColumn(CloseOnEscape) { Gap = StackGap.Sm };
            _column.Add(_grid);
            _host.Add(_column);

            _presetRow = new WrapPanel
            {
                Name = PresetRowName,
                HSpacing = ThemeManager.Current.SpacingSm,
                VSpacing = ThemeManager.Current.SpacingSm,
                Visible = false,
            };
            _column.Add(_presetRow);
        }

        /// <summary>The thumbnails of the row on show, for tests; a completed task when none is loading.</summary>
        internal Task Loading { get; private set; } = Task.CompletedTask;

        internal IReadOnlyList<Tooltip> Tooltips => _tooltips;

        internal IReadOnlyList<Tooltip> PresetTooltips => _presetTooltips;

        private void HookPresets(AdjustmentTile tile, AdjustmentKind kind)
        {
            if (_presets is null)
                return;
            void Show() => ShowPresets(kind, tile);
            tile.RightClicked += Show;
            tile.LongPressed += Show;
            _unhook.Add(() =>
            {
                tile.RightClicked -= Show;
                tile.LongPressed -= Show;
            });
        }

        private void ShowPresets(AdjustmentKind kind, AdjustmentTile opener)
        {
            _opener = opener;
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            foreach (var old in _presetRow.Children.ToList())
                _presetRow.Remove(old);
            foreach (var tip in _presetTooltips)
                tip.Target = null;
            _presetTooltips.Clear();

            var presets = AdjustmentDefaults.PresetsFor(kind);
            var tiles = new List<PresetThumbnailTile>();
            foreach (var preset in presets)
            {
                var tile = new PresetThumbnailTile { Caption = preset.Name, Width = EditorMetrics.PresetTileSmallW };
                tile.Click += () => ApplyPreset(kind, preset);
                // Most names are wider than a small tile, whose caption trims; the tooltip carries the whole name.
                _presetTooltips.Add(new Tooltip { Target = tile, Text = preset.Name });
                tiles.Add(tile);
                _presetRow.Add(tile);
            }
            // Visible's setter asks the host for a layout, so the row opens without a stale gap.
            _presetRow.Visible = true;
            Loading = LoadAsync(presets, tiles, _loadCts.Token);
        }

        private async Task LoadAsync(
            ImmutableArray<AdjustmentPreset> presets,
            List<PresetThumbnailTile> tiles,
            CancellationToken ct
        )
        {
            try
            {
                var source = await _presets!.Thumbnail(EditorMetrics.PresetThumbRender, ct).ConfigureAwait(true);
                if (source is null || ct.IsCancellationRequested)
                    return;
                var pictures = await Task.Run(
                        () => presets.Select(p => AdjustmentPresetThumbnails.Render(source, p.Parameters)).ToArray(),
                        ct
                    )
                    .ConfigureAwait(true);
                if (ct.IsCancellationRequested)
                    return;
                for (int i = 0; i < tiles.Count; i++)
                    tiles[i].Thumbnail = pictures[i];
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The row was replaced or the panel went away; its pictures belong to nobody now.
            }
        }

        private void ApplyPreset(AdjustmentKind kind, AdjustmentPreset preset)
        {
            HidePresets();
            Applying = ApplyAsync(kind, preset);
        }

        internal Task Applying { get; private set; } = Task.CompletedTask;

        private async Task ApplyAsync(AdjustmentKind kind, AdjustmentPreset preset)
        {
            var presets = _presets!;
            try
            {
                await presets.Apply(kind, preset).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                presets.OnFault?.Invoke(kind, ex);
            }
        }

        private void HidePresets()
        {
            _loadCts?.Cancel();
            _presetRow.Visible = false;
        }

        // A focused preset tile would be left hidden with the row, so focus goes back to the tile that opened it.
        private bool CloseOnEscape()
        {
            if (!_presetRow.Visible)
                return false;
            HidePresets();
            for (Control? ancestor = _opener; ancestor is not null; ancestor = ancestor.Parent)
                if (ancestor is Window window)
                {
                    window.SetFocus(_opener, focusVisible: true);
                    break;
                }
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            foreach (var unhook in _unhook)
                unhook();
            _host.Remove(_column);
        }
    }

    /// <summary>The panel's column, which an Escape bubbling up from any tile in it reaches.</summary>
    private sealed class EscapableColumn(Func<bool> closeOnEscape) : StackPanel
    {
        private const int VkEscape = 0x1B;

        protected override bool OnKeyDown(int keyCode) => (keyCode == VkEscape && closeOnEscape()) || base.OnKeyDown(keyCode);
    }
}

/// <summary>
/// What the Adjustments panel's preset row needs from its host (spec §6.4): the picture a preset thumbnail
/// starts from, at a given long edge (null when there is none), and how to add a layer from a preset.
/// </summary>
public sealed record AdjustmentPresetActions(
    Func<int, CancellationToken, Task<ThumbnailBitmap?>> Thumbnail,
    Func<AdjustmentKind, AdjustmentPreset, Task> Apply,
    Action<AdjustmentKind, Exception>? OnFault = null
);
