using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Primitives;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>Where the context bar goes (spec §7.6). Pure, so its three rules are tested without a window.</summary>
public static class ContextBarPlacement
{
    /// <summary>
    /// The bar's top-left, in the viewport's DIPs: centred under <paramref name="selection"/>, above it when the space
    /// below cannot hold the bar, at the viewport's foot when neither side can, and clamped inside the viewport by
    /// <paramref name="gap"/> on every edge.
    /// </summary>
    public static (int X, int Y) Place(
        RectD selection,
        int barWidth,
        int barHeight,
        int viewportWidth,
        int viewportHeight,
        int gap
    )
    {
        int x = (int)Math.Round(selection.X + (selection.Width - barWidth) / 2.0);
        x = Clamp(x, gap, viewportWidth - gap - barWidth);

        int below = (int)Math.Ceiling(selection.Y + selection.Height) + gap;
        int above = (int)Math.Floor(selection.Y) - gap - barHeight;
        int y =
            below + barHeight + gap <= viewportHeight ? below
            : above >= gap ? above
            : viewportHeight - gap - barHeight;
        return (x, Clamp(y, gap, viewportHeight - gap - barHeight));
    }

    // A viewport smaller than the bar pins it to the leading gap rather than letting Math.Clamp throw on min > max.
    private static int Clamp(int value, int min, int max) => max < min ? min : Math.Clamp(value, min, max);
}

/// <summary>
/// The context bar (spec §7.6): the likely next steps after a selection, floating under it in the canvas overlay.
/// Every action is an existing command id, so the bar, the menus and the chords cannot disagree about what runs or
/// whether it can; an action whose feature is off is never built.
/// </summary>
public sealed class ContextBar
{
    private sealed record BarAction(CommandId Command, string Text, IconKind? Icon, CustomIconPainter? Glyph);

    private static readonly ImmutableArray<BarAction> Actions =
    [
        new(CommandId.Fill, "Fill", IconKind.PaintBucket, null),
        new(CommandId.ContentAwareFill, "Content-Aware Fill", null, EditorGlyphs.ContentAwareFill),
        new(CommandId.AddLayerMaskFromSelection, "Mask", IconKind.SquareDot, null),
        new(CommandId.InvertSelection, "Invert", IconKind.Contrast, null),
        new(CommandId.Deselect, "", IconKind.X, null),
    ];

    // The Select menu's rows that are not on the bar itself, with the menu's own text.
    private static readonly ImmutableArray<(CommandId Command, string Text)> MoreActions =
    [
        (CommandId.SelectAll, "All"),
        (CommandId.ReselectLast, "Reselect"),
        (CommandId.ToolQuickMask, "Edit in Quick Mask Mode"),
    ];

    private readonly CommandDispatcher _commands;
    private readonly List<(Button Button, CommandId Command)> _buttons = [];
    private readonly ImmutableArray<(CommandId Command, string Text)> _more;

    public ContextBar(CommandDispatcher commands, EditorFeatures features)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = commands;
        var tokens = ThemeManager.Current;
        Root = new Inline
        {
            Name = "context-bar",
            Gap = StackGap.Xs,
            Surface = SurfaceLevel.Overlay,
            ShowBorder = true,
            CornerRadius = tokens.RadiusMd,
            Padding = new Padding(tokens.SpacingXs),
            Visible = false,
        };

        foreach (var action in Actions)
        {
            if (!EditorFeatureMap.IsEnabled(action.Command, features))
                continue;
            var id = action.Command;
            var button = new Button
            {
                Text = action.Text,
                Icon = action.Icon,
                CustomIcon = action.Glyph,
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.Sm,
                Command = new RelayCommand(() => _ = _commands.InvokeAsync(id)),
            };
            _buttons.Add((button, id));
            EditorTooltips.Command(button, id, action.Text.Length > 0 ? action.Text : "Deselect");
            Root.Add(button);
        }

        _more = [.. MoreActions.Where(a => EditorFeatureMap.IsEnabled(a.Command, features))];
        if (!_more.IsEmpty)
        {
            MoreButton = new Button
            {
                Icon = IconKind.Ellipsis,
                Variant = ButtonVariant.Ghost,
                Size = ButtonSize.Sm,
            };
            MoreButton.Command = new RelayCommand(ShowMore);
            EditorTooltips.Rich(MoreButton, "More", null, "The other Select commands.");
            Root.Add(MoreButton);
        }
    }

    /// <summary>The bar itself, for the host to add to the canvas overlay and position.</summary>
    public Inline Root { get; }

    /// <summary>The More button, or null when no More action's feature is on.</summary>
    public Button? MoreButton { get; }

    /// <summary>The actions built on the bar, in order.</summary>
    public IReadOnlyList<CommandId> Built => [.. _buttons.Select(b => b.Command)];

    /// <summary>The actions the More menu lists, in order.</summary>
    public IReadOnlyList<CommandId> More => [.. _more.Select(m => m.Command)];

    /// <summary>The button for <paramref name="command"/>, or null when it is not on the bar.</summary>
    public Button? ButtonFor(CommandId command) => _buttons.FirstOrDefault(b => b.Command == command).Button;

    /// <summary>
    /// Shows the bar beside <paramref name="selection"/> (DIPs, in the viewport's space) and returns where its top-left
    /// goes, or hides it and returns null when there is no selection, nothing was built, the viewport is empty or the
    /// host <paramref name="suppressed"/> it. Each action's enabled state is re-read from the dispatcher.
    /// </summary>
    public (int X, int Y)? Update(RectD? selection, int viewportWidth, int viewportHeight, bool suppressed)
    {
        if (selection is not { } bounds || suppressed || Root.Children.Count == 0 || viewportWidth <= 0 || viewportHeight <= 0)
        {
            Root.Visible = false;
            return null;
        }

        foreach (var (button, command) in _buttons)
            button.Enabled = _commands.CanExecute(command);
        if (MoreButton is not null)
            MoreButton.Enabled = _more.Any(m => _commands.CanExecute(m.Command));

        Root.Visible = true;
        var size = Root.Measure(new Size(int.MaxValue, int.MaxValue));
        return ContextBarPlacement.Place(
            bounds,
            size.Width,
            size.Height,
            viewportWidth,
            viewportHeight,
            ThemeManager.Current.SpacingSm
        );
    }

    private void ShowMore()
    {
        if (MoreButton is null)
            return;
        var menu = new ContextMenu();
        foreach (var (command, text) in _more)
        {
            var id = command;
            menu.Items.Add(
                new MenuItem
                {
                    Text = text,
                    IsEnabled = _commands.CanExecute(id),
                    Command = new RelayCommand(() => _ = _commands.InvokeAsync(id)),
                }
            );
        }
        menu.ShowAtControl(MoreButton);
    }
}
