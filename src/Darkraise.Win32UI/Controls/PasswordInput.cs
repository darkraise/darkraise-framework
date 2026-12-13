namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Password entry mirroring the web template's <c>&lt;PasswordInput&gt;</c>: a single bordered
/// surface with a masked field on the left and an eye toggle on the right that reveals or hides the
/// value. Built as a composite (<see cref="Panel"/> + borderless <see cref="TextBox"/> +
/// <see cref="PasswordVisibilityToggle"/>), the same shape <see cref="NumberInput"/> uses.
/// </summary>
public class PasswordInput : Panel
{
    private const int ToggleWidth = 36;

    private readonly TextBox _input;
    private readonly PasswordVisibilityToggle _toggle;
    private bool _fieldFocused;

    public PasswordInput()
    {
        UsesBoxModel = true;
        Padding = Padding.Zero;

        var dock = new DockLayout();
        Layout = dock;

        // Add the toggle first so the Right dock claims its column before the field fills the rest.
        _toggle = new PasswordVisibilityToggle { Width = ToggleWidth };
        _toggle.Toggled += OnTogglePressed;
        Add(_toggle);
        dock.SetDockPosition(_toggle, DockPosition.Right);

        _input = new TextBox { Flat = true, IsPassword = true }; // wrapper owns the border; the field is chromeless
        _input.FocusGained += OnFieldFocusChanged;
        _input.FocusLost += OnFieldFocusChanged;
        _input.FocusVisibleChanged += OnFieldFocusChanged;
        Add(_input);
        dock.SetDockPosition(_input, DockPosition.Fill);
    }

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
            if (_input.HasError == value)
                return;
            _input.HasError = value;
            // The wrapper owns the visible chrome (the inner TextBox is Flat), so the error
            // border lives in this control's box style, not the input's.
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>The glyph used to mask the value (default <c>●</c>).</summary>
    public char PasswordChar
    {
        get => _input.PasswordChar;
        set => _input.PasswordChar = value;
    }

    /// <summary>True when the value is shown as plain text (eye toggled on).</summary>
    public bool Revealed
    {
        get => !_input.IsPassword;
        set
        {
            if (Revealed == value)
                return;
            SetRevealed(value);
        }
    }

    public event Action<string>? TextChanged
    {
        add => _input.TextChanged += value;
        remove => _input.TextChanged -= value;
    }

    /// <summary>Raised when visibility toggles; the argument is the new revealed state.</summary>
    public event Action<bool>? VisibilityChanged;

    /// <summary>Give the inner field keyboard focus.</summary>
    public void Focus() => _input.Focus();

    internal TextBox InputBox => _input;
    internal PasswordVisibilityToggle ToggleForTest => _toggle;

    private void OnTogglePressed()
    {
        if (!Enabled)
            return;
        SetRevealed(!Revealed);
        _input.Focus(); // keep typing focus on the field after the click
    }

    private void SetRevealed(bool revealed)
    {
        _input.IsPassword = !revealed;
        _toggle.Revealed = revealed;
        VisibilityChanged?.Invoke(revealed);
    }

    private void OnFieldFocusChanged()
    {
        _fieldFocused = _input.IsFocused;
        InvalidateBoxStyle();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        // Enabled isn't virtual, so this layout pass is the sync point for the field and toggle
        // (the demo sets Enabled in an object initializer).
        _input.Enabled = Enabled;
        _toggle.Enabled = Enabled;
        base.ArrangeOverride(bounds);
    }

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        // Error outranks focus (TextBox's order): typing in an invalid field keeps the
        // Destructive border; the keyboard halo below still signals focus.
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
            // §6/TI-6: the halo is keyboard-only; TI-8: it turns destructive while invalid.
            FocusRing = _input.IsFocusVisible && Enabled ? FocusRing.Halo(Tokens, HasError ? Tokens.Destructive : null) : null,
            ClipChildren = true, // clip the toggle column corners to the radius
        };
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }
}

/// <summary>
/// The right-edge eye toggle of a <see cref="PasswordInput"/>: a square button showing
/// <see cref="IconKind.Eye"/> while the value is masked and <see cref="IconKind.EyeOff"/> while it
/// is revealed. Mirrors the web template's <c>.dr-password-input-trigger</c>.
/// </summary>
internal sealed class PasswordVisibilityToggle : Control
{
    public PasswordVisibilityToggle()
    {
        Cursor = CursorType.Hand;
        UsesBoxModel = false; // the PasswordInput wrapper owns the border/background
    }

    /// <summary>Raised on a left-click (when enabled) so the host flips visibility.</summary>
    public event Action? Toggled;

    private bool _revealed;
    private bool _hovered;

    public bool Revealed
    {
        get => _revealed;
        set
        {
            if (_revealed == value)
                return;
            _revealed = value;
            Invalidate();
        }
    }

    internal IconKind CurrentIconForTest => _revealed ? IconKind.EyeOff : IconKind.Eye;

    public override Size MeasureOverride(Size available) => new(HasExplicitWidth ? AuthoredWidth : 36, Tokens.ControlHeight);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        const float icon = 16f; // web [&_svg]:size-4
        var color = _hovered ? Tokens.Foreground : Tokens.ForegroundMuted;
        IconPainter.Stroke(
            ctx,
            _revealed ? IconKind.EyeOff : IconKind.Eye,
            area.X + (area.Width - icon) / 2f,
            area.Y + (area.Height - icon) / 2f,
            icon,
            color
        );
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        _hovered = true;
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hovered = false;
        Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int mx, int my)
    {
        base.OnMouseDown(button, mx, my);
        if (button != MouseButton.Left || !Enabled)
            return;
        Toggled?.Invoke();
    }
}
