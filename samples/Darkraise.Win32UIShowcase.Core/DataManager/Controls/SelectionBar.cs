namespace Darkraise.Win32UIShowcase.DataManager.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// App-local bulk-action bar (spec §2.3): a <c>SelectionFill</c> panel that appears while rows are
/// checked — a count label, ghost "Assign role" / "Deactivate" buttons, a destructive-tinted
/// "Delete", and an icon-only close that clears the selection. Not a framework control; an honest
/// <see cref="Panel"/> composition of primitives.
/// </summary>
public sealed class SelectionBar : Panel
{
    private readonly Label _count;
    private readonly Button _delete;

    public SelectionBar()
    {
        var tokens = ThemeManager.Current;
        Padding = new Padding(tokens.SpacingMd, tokens.SpacingXs, tokens.SpacingSm, tokens.SpacingXs);

        _count = View.Label("0 users selected").FontSize(FontSize.Small).Build();
        _count.FontWeight = 600;

        var assign = GhostButton("Assign role", IconKind.Shield, () => AssignRoleClicked?.Invoke());
        var deactivate = GhostButton("Deactivate", IconKind.UserMinus, () => DeactivateClicked?.Invoke());
        _delete = GhostButton("Delete", IconKind.Trash2, () => DeleteClicked?.Invoke());
        _delete.CustomColors = DestructiveGhost(tokens);

        var close = View.Button("")
            .Variant(ButtonVariant.Ghost)
            .Size(ButtonSize.Sm)
            .OnClick(() => ClearClicked?.Invoke())
            .Build();
        close.Icon = IconKind.X;
        close.IconSize = 14f;

        var left = View.HStack(_count, assign, deactivate, ToolbarSeparator.Build(18), _delete)
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();

        Add(View.DockPanel().Dock(close, DockPosition.Right).Fill(left).Build());
    }

    public string CountText
    {
        get => _count.Text;
        set => _count.Text = value;
    }

    public event Action? AssignRoleClicked;
    public event Action? DeactivateClicked;
    public event Action? DeleteClicked;
    public event Action? ClearClicked;

    protected override BoxStyle ComputeBoxStyle()
    {
        var tokens = ThemeManager.Current;
        return base.ComputeBoxStyle() with
        {
            Background = tokens.SelectionFill,
            BorderColor = tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(tokens.RadiusMd),
        };
    }

    protected override void OnThemeChanged()
    {
        base.OnThemeChanged();
        // CustomColors bakes concrete colors, so re-resolve the destructive tint on every flip.
        _delete.CustomColors = DestructiveGhost(ThemeManager.Current);
    }

    private static Button GhostButton(string text, IconKind icon, Action onClick)
    {
        var button = View.Button(text).Variant(ButtonVariant.Ghost).Size(ButtonSize.Sm).OnClick(onClick).Build();
        button.Icon = icon;
        button.IconSize = 14f;
        return button;
    }

    // A ghost-weight button that rests transparent with destructive ink and a faint red hover wash.
    private static ColorSet DestructiveGhost(ThemeTokens tokens) =>
        new(
            Color.Transparent,
            tokens.Destructive.Base.WithAlpha(28),
            tokens.Destructive.Base.WithAlpha(48),
            tokens.Destructive.Base
        );
}
