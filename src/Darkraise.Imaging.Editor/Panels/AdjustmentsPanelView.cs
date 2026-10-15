using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The Adjustments panel (v0.7b): a three-column grid of glyph tiles (spec §6.4), one per FR-DOC-06 tier-1 adjustment kind
/// (<see cref="AdjustmentDefaults.Tier1"/>). Each tile's <see cref="Button.Command"/> invokes that
/// kind's <see cref="CommandId"/> through the SAME <see cref="CommandDispatcher"/> the Layer menu's own
/// row binds (<see cref="AdjustmentCoordinator.CommandFor"/>).
///
/// <para>This panel holds NO creation logic of its own. It never touches <see cref="AdjustmentCoordinator"/>
/// directly, never builds a command, and never decides placement or selection — routing around the
/// dispatcher to do any of that would give creation a second path with its own behaviour, which is
/// exactly the drift the one shared command id per kind exists to prevent.</para>
/// </summary>
public static class AdjustmentsPanelView
{
    /// <summary>
    /// Builds the panel and adds it to <paramref name="host"/>. There is no per-document state to keep
    /// in sync — the panel only invokes command ids — so unlike <see cref="ColorPanelView.Attach"/> the
    /// returned handle never has anything to react to; disposing it just removes the grid.
    /// </summary>
    public static IDisposable Attach(Panel host, CommandDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(dispatcher);
        return new Attachment(host, dispatcher);
    }

    /// <summary>The tiles in <see cref="AdjustmentDefaults.Tier1"/> order, for tests.</summary>
    internal static IReadOnlyList<Button> ButtonsForTest(Panel host) =>
        host.Children.OfType<UniformGrid>().SelectMany(grid => grid.Children).OfType<Button>().ToArray();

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
        private readonly UniformGrid _grid;
        private readonly List<Tooltip> _tooltips = [];
        private bool _disposed;

        public Attachment(Panel host, CommandDispatcher dispatcher)
        {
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
                var tile = new Button
                {
                    Name = kind.ToString(),
                    Text = TileLabelFor(kind),
                    CustomIcon = EditorGlyphs.For(kind),
                    IconPosition = Button.IconPlacement.Above,
                    IconSize = EditorMetrics.Glyph,
                    Variant = ButtonVariant.Ghost,
                    Size = ButtonSize.Sm,
                    Height = EditorMetrics.AdjustmentTileHeight,
                    Command = new RelayCommand(() => _ = dispatcher.InvokeAsync(commandId)),
                };
                _tooltips.Add(new Tooltip { Target = tile, Text = AdjustmentDefaults.NameFor(kind) });
                _grid.Add(tile);
            }

            _host.Add(_grid);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _host.Remove(_grid);
        }
    }
}
