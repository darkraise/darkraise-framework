using System.ComponentModel;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>The editor's own status line and the subscription that keeps it in step with its <see cref="EditorStatus"/>.</summary>
public sealed record StatusLine(Panel Root, IDisposable Attachment);

/// <summary>
/// The status line <see cref="ImageEditorWorkspace.CreateView"/> docks (redesign spec §5.5): Shift, Ctrl and Alt
/// chips, the held ones in the accent's soft fill, then the driving tool's hint. A host that mirrors the status into
/// a line of its own reads <see cref="EditorStatus.Hint"/> and <see cref="EditorStatus.Modifiers"/> instead.
/// </summary>
public static class StatusLineView
{
    internal const string RootName = "statusLine";
    internal const string HintName = "statusHint";

    public static StatusLine Build(EditorStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        var tokens = ThemeManager.Current;
        var root = new Inline
        {
            Name = RootName,
            Gap = StackGap.Xs,
            Height = EditorMetrics.StatusHeight,
        };
        root.Padding = new Padding(tokens.SpacingSm, 0, tokens.SpacingSm, 0);

        ModifierChip[] chips = [new("Shift", KeyModifiers.Shift), new("Ctrl", KeyModifiers.Ctrl), new("Alt", KeyModifiers.Alt)];
        foreach (var chip in chips)
            root.Add(chip);
        var hint = new Label
        {
            Name = HintName,
            FontSizeKind = FontSize.Sm,
            TextColor = ThemeColor.Muted,
        };
        root.Add(hint);

        void Refresh()
        {
            foreach (var chip in chips)
                chip.IsHeld = (status.Modifiers & chip.Key) != 0;
            hint.Text = status.Hint;
        }

        void OnStatusChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(EditorStatus.Hint) or nameof(EditorStatus.Modifiers))
                Refresh();
        }

        Refresh();
        status.PropertyChanged += OnStatusChanged;
        return new StatusLine(root, new Subscription(() => status.PropertyChanged -= OnStatusChanged));
    }

    internal static IReadOnlyList<ModifierChip> ChipsForTest(StatusLine line) => [.. line.Root.Children.OfType<ModifierChip>()];

    internal static Label HintForTest(StatusLine line) => line.Root.Children.OfType<Label>().Single(l => l.Name == HintName);

    private sealed class Subscription(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}

/// <summary>One modifier key on the status line: outlined while up, the accent's soft fill while held.</summary>
internal sealed class ModifierChip : Control
{
    private bool _isHeld;

    public ModifierChip(string text, KeyModifiers key)
    {
        Text = text;
        Key = key;
        IsHitTestVisible = false;
    }

    public string Text { get; }

    public KeyModifiers Key { get; }

    public bool IsHeld
    {
        get => _isHeld;
        set
        {
            if (_isHeld == value)
                return;
            _isHeld = value;
            Invalidate();
        }
    }

    internal Color? Fill => _isHeld ? ThemeManager.Current.SelectionFill : null;

    internal Color Ink => _isHeld ? ThemeManager.Current.Foreground : ThemeManager.Current.ForegroundMuted;

    public override Size MeasureOverride(Size available)
    {
        var tokens = ThemeManager.Current;
        var (width, _) = ThemeRenderer.MeasureText(Text, tokens.FontSizeCaption);
        return new Size((int)MathF.Ceiling(width) + tokens.SpacingXs * 2, EditorMetrics.ChipSize);
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => Paint(ctx, contentArea);

    internal void Paint(IDrawingContext ctx, Rectangle area)
    {
        var tokens = ThemeManager.Current;
        if (Fill is { } fill)
            ctx.FillRoundedRect(area.X, area.Y, area.Width, area.Height, tokens.RadiusSm, fill);
        else
            ctx.DrawRoundedRect(
                area.X + 0.5f,
                area.Y + 0.5f,
                area.Width - 1,
                area.Height - 1,
                tokens.RadiusSm,
                tokens.BorderSubtle
            );
        ctx.DrawText(
            Text,
            tokens.FontFamily,
            tokens.FontSizeCaption,
            0,
            Ink,
            area.X,
            area.Y,
            area.Width,
            area.Height,
            hAlign: 1,
            vAlign: 1
        );
    }
}
