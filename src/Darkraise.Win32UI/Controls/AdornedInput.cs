namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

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
        ApplyAffixInset();
        Layout = _dock;

        _input = input;
        _input.Flat = true; // the wrapper owns the border/background/focus-ring
        _input.FocusGained += OnFieldFocusChanged;
        _input.FocusLost += OnFieldFocusChanged;
        Add(_input);
        _dock.SetDockPosition(_input, DockPosition.Fill);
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

    /// <summary>Leading control (docked left). Assigning replaces the previous prefix without disposing it.</summary>
    public Control? Prefix
    {
        get => _prefix;
        set => SetAffix(ref _prefix, value, DockPosition.Left);
    }

    /// <summary>Trailing control (docked right). Assigning replaces the previous suffix without disposing it.</summary>
    public Control? Suffix
    {
        get => _suffix;
        set => SetAffix(ref _suffix, value, DockPosition.Right);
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
        }
        // DockLayout arranges in child order and a Fill child consumes the whole remaining rect,
        // so the field must stay the LAST docked child after any affix change.
        Detach(_input);
        Add(_input);
        _dock.SetDockPosition(_input, DockPosition.Fill);
        RequestHostLayout();
        Invalidate();
    }

    // Affixes share the field's horizontal leading zone: inset them from the rounded border by
    // the same amount the flat field insets its own text, so a prefix glyph doesn't sit against
    // the corner. The field-to-text gap is already handled by the flat field's own text padding.
    private void ApplyAffixInset() => Padding = new Padding(Tokens.SpacingSm, 0);

    private void OnFieldFocusChanged()
    {
        _fieldFocused = _input.IsFocused;
        InvalidateBoxStyle(animate: false);
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var border =
            HasError ? Tokens.Destructive.Base
            : _fieldFocused ? Tokens.Primary.Base
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Background,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = _fieldFocused ? FocusRing.Input(Tokens) : null,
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
