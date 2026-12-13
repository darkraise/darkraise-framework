namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A single-line text field with optional inner leading (<see cref="Prefix"/>) and trailing
/// (<see cref="Suffix"/>) controls — a search icon, a clear button, a unit label, etc. — laid out
/// in one bordered, focus-within surface. Generalizes <see cref="NumberInput"/>: a flat inner
/// <see cref="TextBox"/> fills the middle while the prefix docks left and the suffix docks right.
/// </summary>
public class AdornedInput : Panel
{
    private readonly TextBox _input;
    private readonly DockLayout _dock = new();
    private Control? _prefix;
    private Control? _suffix;
    private bool _fieldFocused;

    public AdornedInput()
        : this(new TextBox()) { }

    public AdornedInput(TextBox input)
    {
        UsesBoxModel = true;
        Layout = _dock;

        _input = input;
        _input.Flat = true; // the wrapper owns the border/background/focus-ring
        _input.FocusGained += OnFieldFocusChanged;
        _input.FocusLost += OnFieldFocusChanged;
        _input.FocusVisibleChanged += OnFieldFocusChanged;
        Add(_input);
        _dock.SetDockPosition(_input, DockPosition.Fill);
        ApplyAffixInset(); // no affixes yet → zero inset
    }

    /// <summary>The inner text field — lets a host wire the caret, selection, or a context menu.</summary>
    internal TextBox InputBox => _input;

    public string Text
    {
        get => _input.Text;
        set => _input.Text = value;
    }

    public string Placeholder
    {
        get => _input.Placeholder;
        set => _input.Placeholder = value;
    }

    public bool HasError
    {
        get => _input.HasError;
        set
        {
            _input.HasError = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public event Action<string>? TextChanged
    {
        add => _input.TextChanged += value;
        remove => _input.TextChanged -= value;
    }

    public event Action? Submitted
    {
        add => _input.Submitted += value;
        remove => _input.Submitted -= value;
    }

    public void Focus() => _input.Focus();

    /// <summary>
    /// Leading control (docked left). Assigning replaces the previous prefix without disposing it. When
    /// the assigned control is directly a <see cref="Label"/> (e.g. a unit or protocol string), it is
    /// centered vertically to match the inner field's centred text — <see cref="DockLayout"/> stretches
    /// a docked child to the FULL remaining height, and a top-aligned <see cref="Label"/> would otherwise
    /// sit above the field's text instead of on its baseline. Any other control type (including a
    /// container wrapping its own nested <see cref="Label"/>) owns its own painting and is left alone —
    /// the check is direct-child-only, not recursive.
    /// </summary>
    public Control? Prefix
    {
        get => _prefix;
        set => SetAffix(ref _prefix, value, DockPosition.Left);
    }

    /// <summary>Trailing control (docked right). Assigning replaces the previous suffix without disposing it. See <see cref="Prefix"/> for the Label auto-centring rule.</summary>
    public Control? Suffix
    {
        get => _suffix;
        set => SetAffix(ref _suffix, value, DockPosition.Right);
    }

    private bool _suffixFillsEdge;

    /// <summary>
    /// Whether the suffix sits flush against the surface instead of being inset to where the text
    /// sits. A text affix — a unit, a currency mark — belongs on the text's own inset; a full-height
    /// column that draws its own divider and is clipped to the surface's radius, such as a
    /// <see cref="NumberInputStepper"/>, owns the edge, and inset by five pixels it reads as a
    /// floating strip with a gap of sunken surface behind it.
    /// </summary>
    public bool SuffixFillsEdge
    {
        get => _suffixFillsEdge;
        set
        {
            if (_suffixFillsEdge == value)
                return;
            _suffixFillsEdge = value;
            ApplyAffixInset();
            RequestHostLayout();
            Invalidate();
        }
    }

    private void SetAffix(ref Control? slot, Control? value, DockPosition side)
    {
        if (ReferenceEquals(slot, value))
            return;
        if (slot is not null)
        {
            Detach(slot); // caller keeps ownership of the replaced affix (not disposed)
            _dock.RemoveDockPosition(slot); // Detach skips the layout's OnChildRemoved hook, so prune the stale entry
        }
        slot = value;
        if (slot is not null)
        {
            Add(slot);
            _dock.SetDockPosition(slot, side);
            // A text affix (a bare Label) defaults to top-aligned; center it to land on the inner
            // field's baseline. Runs after assignment so a caller can still override it right after
            // (SetAffix is synchronous), and skips every other control type, which paints itself
            // already centred within whatever height DockLayout hands it (Icon, Button, ...).
            if (slot is Label label)
                label.VAlign = 1;
        }
        // DockLayout arranges in child order and a Fill child consumes the whole remaining rect,
        // so the field must stay the LAST docked child after any affix change.
        Detach(_input);
        Add(_input);
        _dock.SetDockPosition(_input, DockPosition.Fill);
        ApplyAffixInset(); // pad only the sides that now carry an affix
        RequestHostLayout();
        Invalidate();
    }

    // Inset an affix from the rounded border by the field's own inner text padding, so the affix
    // sits exactly where the text sits (respecting the textbox's inner padding). Only the side that
    // actually carries an affix is padded, so a field without one keeps its normal single padding
    // (no double inset). The field-to-text gap is handled by the flat field's own text padding.
    [ThemeExempt(
        "zeros = no vertical inset / no inset on a side without an affix — structural absence; the live metric "
            + "is TextBox.InnerTextPadding, which is already token-driven"
    )]
    private void ApplyAffixInset()
    {
        int inset = TextBox.InnerTextPadding;
        Padding = new Padding(_prefix is null ? 0 : inset, 0, _suffix is null || _suffixFillsEdge ? 0 : inset, 0);
    }

    private void OnFieldFocusChanged()
    {
        _fieldFocused = _input.IsFocused;
        InvalidateBoxStyle(animate: false);
    }

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        var border =
            HasError ? Tokens.Destructive.Base
            : _fieldFocused ? Tokens.Primary.Base
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
            FieldEdge = WindowsAppearance.Edge(Enabled, _fieldFocused, HasError),
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            // §6/TI-6: the halo is keyboard-only, keyed off the INNER field's ring state.
            FocusRing = _input.IsFocusVisible ? FocusRing.Halo(Tokens, HasError ? Tokens.Destructive : null) : null,
            ClipChildren = true, // clip the affix corners to the radius
        };
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        // Clicking the surface (padding / border gaps) focuses the field; affix controls keep their own hits.
        if (button == MouseButton.Left)
            _input.Focus();
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        ApplyAffixInset(); // density switch changes SpacingSm — keep the affix inset in step
        InvalidateBoxStyle();
        RequestHostLayout();
    }
}
