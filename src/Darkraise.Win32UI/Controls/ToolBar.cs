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
    // separation between adjacent targets".
    private int Spacing => Tokens.SpacingXs;
    private const int SeparatorInset = 6;
    private const int DefaultMainExtent = 240;

    private Orientation _orientation = Orientation.Horizontal;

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

    /// <summary>Variant applied to buttons created by <see cref="AddButton"/>/<see cref="AddIconButton"/>.</summary>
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

    /// <summary>A single-select toggle group (joined pills) via <see cref="SegmentedControl"/>; wire SelectionChanged.</summary>
    public SegmentedControl AddToggleGroup(params string[] options)
    {
        var group = new SegmentedControl { SizeVariant = FontSize.Sm };
        foreach (var option in options)
            group.AddItem(option);
        Add(group);
        return group;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceHeader,
            // A hairline on the trailing cross edge, drawn by the renderer as a real per-edge box-model
            // border: the bottom for a horizontal bar, the right for a vertical one.
            BorderColor = Tokens.Border,
            BorderThickness =
                _orientation == Orientation.Horizontal ? new BorderThickness(0, 0, 0, 1) : new BorderThickness(0, 0, 1, 0),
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
        int thickness = Tokens.ControlHeight + 8;
        return _orientation == Orientation.Horizontal
            ? new Size(
                HasExplicitWidth ? Width
                    : available.Width < int.MaxValue / 2 ? available.Width
                    : DefaultMainExtent,
                HasExplicitHeight ? Height : thickness
            )
            : new Size(
                HasExplicitWidth ? Width : thickness,
                HasExplicitHeight ? Height
                    : available.Height < int.MaxValue / 2 ? available.Height
                    : DefaultMainExtent
            );
    }
}
