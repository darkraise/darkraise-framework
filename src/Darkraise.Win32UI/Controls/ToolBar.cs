namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A horizontal or vertical bar of actions — buttons, icon buttons, toggles, separators, labels and a
/// flexible spacer — over a header surface. Items are real child <see cref="Control"/>s, so anything can be
/// added via <see cref="ContainerControl.Add"/>; the <c>Add*</c> helpers build the common items consistently.
/// </summary>
public class ToolBar : ContainerControl
{
    // navigation.md ToolBar Anatomy: "item gap is SpacingXs (4) — the mandated minimum
    // separation between adjacent targets". Already the smallest gap on the axis, so no
    // Variant reads it differently — Ide's "tighter" look comes from thickness, not gap.
    private static int Spacing => Tokens.SpacingXs;
    private const int SeparatorInset = 6;
    private const int DefaultMainExtent = 240;

    private Orientation _orientation = Orientation.Horizontal;
    private ToolBarVariant _variant = ToolBarVariant.Default;

    public ToolBar()
    {
        Layout = new ToolBarLayout(_orientation, Spacing);
        UsesBoxModel = true;
    }

    /// <summary>Horizontal (default) or vertical. Rebuilds the layout, flips separators, and moves the divider edge.</summary>
    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            Layout = new ToolBarLayout(value, Spacing);
            foreach (var child in Children)
                if (child is Divider d)
                    d.Orientation = SeparatorOrientation;
            InvalidateBoxStyle();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Chrome recipe — background, hairlines, radius, shadow, and thickness. Read live from
    /// <see cref="ComputeBoxStyle"/>/<see cref="MeasureOverride"/> rather than cached, so it needs no
    /// participation in <see cref="OnThemeChanged"/>: those members already re-read <c>Tokens</c> (live
    /// <see cref="Theming.ThemeManager.Current"/>) on every call. The one non-live consumer is toggle-group
    /// size: <see cref="AddToggleGroup"/> bakes it into the <see cref="SegmentedControl"/> it creates, so
    /// this setter re-applies <see cref="ToggleGroupSize"/> to every existing <see cref="SegmentedControl"/>
    /// child — mirroring how the <see cref="Orientation"/> setter above reflows existing <see cref="Divider"/>
    /// children — to keep the result independent of whether <see cref="AddToggleGroup"/> is called before or
    /// after <see cref="Variant"/> is set.
    /// </summary>
    public ToolBarVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            // An even inset on all four edges for the one variant that draws its own edges: a bar with
            // a visible border puts its first and last button against it, which the hairline variants
            // never do because they have no side edge to crowd. Even, not just horizontal — a bar
            // inset further on one axis than the other reads as misaligned inside its own frame.
            Padding = value == ToolBarVariant.Card ? new Padding(Tokens.SpacingSm) : Padding.Zero;
            foreach (var child in Children)
                if (child is SegmentedControl group)
                    group.SizeVariant = ToggleGroupSize(value);
            InvalidateBoxStyle();
            RequestHostLayout();
        }
    }

    /// <summary>
    /// Variant applied to buttons created by <see cref="AddButton"/>/<see cref="AddIconButton"/>.
    /// <see cref="ButtonVariant.Ghost"/> is already this property's own default independent of
    /// <see cref="Variant"/>, so no <see cref="ToolBarVariant"/> member — including <see cref="ToolBarVariant.Ide"/>
    /// — needs to set it: Ide's "Ghost items" is the pre-existing default, not a new behavior.
    /// </summary>
    public ButtonVariant DefaultButtonVariant { get; set; } = ButtonVariant.Ghost;

    /// <summary>Icon edge length applied to icon buttons/toggles so a row reads uniform.</summary>
    public float IconSize { get; set; } = 16f;

    private Orientation SeparatorOrientation =>
        _orientation == Orientation.Horizontal ? Orientation.Vertical : Orientation.Horizontal;

    // ── Structured item API (each returns the created control so callers can wire events) ──

    public Button AddButton(string text, IconKind? icon = null, Action? onClick = null)
    {
        var button = new Button
        {
            Text = text,
            Variant = DefaultButtonVariant,
            Icon = icon,
            IconSize = IconSize,
        };
        if (onClick is not null)
            button.Command = new RelayCommand(onClick);
        Add(button);
        return button;
    }

    public Button AddIconButton(IconKind icon, Action? onClick = null)
    {
        var button = new Button
        {
            Variant = DefaultButtonVariant,
            Icon = icon,
            IconSize = IconSize,
        };
        if (onClick is not null)
            button.Command = new RelayCommand(onClick);
        Add(button);
        return button;
    }

    public Toggle AddToggle(string text, bool isOn = false, Action<bool>? onToggled = null)
    {
        var toggle = new Toggle { Text = text, IsOn = isOn };
        if (onToggled is not null)
            toggle.IsOnChanged += onToggled;
        Add(toggle);
        return toggle;
    }

    public Toggle AddToggle(IconKind icon, bool isOn = false, Action<bool>? onToggled = null)
    {
        var toggle = new Toggle
        {
            Icon = icon,
            IconSize = IconSize,
            IsOn = isOn,
        };
        if (onToggled is not null)
            toggle.IsOnChanged += onToggled;
        Add(toggle);
        return toggle;
    }

    /// <summary>A first-class separator: a hairline on the toolbar's cross axis, inset from the edges.</summary>
    public Divider AddSeparator()
    {
        var divider = new Divider { Orientation = SeparatorOrientation, Margin = new Margin(SeparatorInset, SeparatorInset) };
        Add(divider);
        return divider;
    }

    /// <summary>A spacer. <paramref name="size"/> &gt; 0 is a fixed gap; 0 is a flexible spacer that pushes the rest to the end.</summary>
    public Control AddSpacer(int size = 0)
    {
        Control spacer = size > 0 ? new SpacerControl(size) : new ToolBarSpacer();
        Add(spacer);
        return spacer;
    }

    public Label AddLabel(string text)
    {
        var label = new Label { Text = text, TextColor = ThemeColor.Muted };
        Add(label);
        return label;
    }

    /// <summary>
    /// A single-select toggle group (joined pills) via <see cref="SegmentedControl"/>; wire SelectionChanged.
    /// Sized Sm for <see cref="ToolBarVariant.Default"/> (the pre-Variant behavior, unconditionally Sm) and
    /// <see cref="ToolBarVariant.Ide"/> (the compact VS look); Flat/Elevated leave <see cref="SegmentedControl"/>
    /// at its own Md default since neither chrome style calls for compression. The size is baked in at add
    /// time, but the <see cref="Variant"/> setter re-applies it to every existing group, so setting
    /// <see cref="Variant"/> before or after this call gives the same result.
    /// </summary>
    public SegmentedControl AddToggleGroup(params string[] options)
    {
        var group = new SegmentedControl { SizeVariant = ToggleGroupSize(_variant) };
        foreach (var option in options)
            group.AddItem(option);
        Add(group);
        return group;
    }

    private static FontSize ToggleGroupSize(ToolBarVariant variant) =>
        variant is ToolBarVariant.Default or ToolBarVariant.Ide ? FontSize.Sm : FontSize.Md;

    protected override BoxStyle ComputeBoxStyle() =>
        _variant switch
        {
            ToolBarVariant.Flat => BoxStyle.Default,
            ToolBarVariant.Card => new()
            {
                Background = Tokens.SurfaceHeader,
                BorderColor = Tokens.Border,
                BorderThickness = new BorderThickness(1),
                Radius = new CornerRadius(Tokens.RadiusMd),
            },
            ToolBarVariant.Elevated => new()
            {
                Background = Tokens.SurfaceHeader,
                Radius = new CornerRadius(Tokens.RadiusMd),
                Shadows = Tokens.Raise1,
            },
            // The VS look: hairlines on BOTH cross-axis edges, not just the trailing one.
            ToolBarVariant.Ide => new()
            {
                Background = Tokens.Surface2,
                BorderColor = Tokens.Border,
                BorderThickness =
                    _orientation == Orientation.Horizontal ? new BorderThickness(0, 1, 0, 1) : new BorderThickness(1, 0, 1, 0),
            },
            _ => new()
            {
                Background = Tokens.SurfaceHeader,
                // A hairline on the trailing cross edge, drawn by the renderer as a real per-edge box-model
                // border: the bottom for a horizontal bar, the right for a vertical one.
                BorderColor = Tokens.Border,
                BorderThickness =
                    _orientation == Orientation.Horizontal ? new BorderThickness(0, 0, 0, 1) : new BorderThickness(0, 0, 1, 0),
            },
        };

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        // Spacing is baked into the ToolBarLayout instance, so a density change must rebuild it.
        Layout = new ToolBarLayout(_orientation, Spacing);
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available)
    {
        // Read live off Tokens (== ThemeManager.Current) every call rather than caching per-Variant —
        // MeasureOverride already re-runs on layout, so a live switch tracks a density/theme change with
        // no separate cache to go stale and no OnThemeChanged participation to add.
        int thickness = _variant == ToolBarVariant.Ide ? Tokens.ControlHeightSm + Tokens.SpacingXs : Tokens.ControlHeight + 8;
        return _orientation == Orientation.Horizontal
            ? new Size(
                HasExplicitWidth ? AuthoredWidth
                    : available.Width < int.MaxValue / 2 ? available.Width
                    : DefaultMainExtent,
                HasExplicitHeight ? AuthoredHeight : thickness
            )
            : new Size(
                HasExplicitWidth ? AuthoredWidth : thickness,
                HasExplicitHeight ? AuthoredHeight
                    : available.Height < int.MaxValue / 2 ? available.Height
                    : DefaultMainExtent
            );
    }
}
