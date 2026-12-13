namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A text input with a flexible, interactive accessory area — one cohesive bordered surface holding
/// an inner <see cref="Textarea"/> (<see cref="Input"/>) over a caller-supplied <see cref="Footer"/>
/// control. The footer holds real, clickable controls (a Send button, icons, a counter) wired to the
/// input's value and events. Mirrors a chat composer / comment box.
/// </summary>
/// <remarks>
/// The "context" the footer reacts to is the <see cref="Input"/> reference itself: read
/// <see cref="TextBox.Text"/>, subscribe to <see cref="TextBox.TextChanged"/>/<see cref="TextBox.Submitted"/>,
/// and call <see cref="Textarea.Clear"/>/<see cref="Textarea.AppendText"/>. <see cref="Value"/>,
/// <see cref="TextChanged"/>, and <see cref="Submitted"/> are proxied here for convenience.
/// </remarks>
public class InputGroup : ContainerControl
{
    private readonly Textarea _input = new() { Flat = true };
    private Control? _footer;
    private bool _focusWithin;

    public InputGroup()
    {
        UsesBoxModel = true;
        Add(_input);
        _input.FocusGained += OnInputFocusGained;
        _input.FocusLost += OnInputFocusLost;
        _input.FocusVisibleChanged += () => InvalidateBoxStyle(animate: false);
        _input.TextChanged += t => TextChanged?.Invoke(t);
    }

    /// <summary>The inner text field — the "context" footer controls read and act on.</summary>
    public Textarea Input => _input;

    /// <summary>Hairline divider between the text and the footer (shown only when a footer is set).</summary>
    public bool ShowFooterDivider { get; set; } = true;

    public bool HasError
    {
        get => _input.HasError;
        set
        {
            _input.HasError = value;
            InvalidateBoxStyle();
        }
    }

    /// <summary>
    /// The accessory control shown below the text (a row of buttons, a counter, etc.). Assigning a
    /// new footer detaches the previous one without disposing it — the caller keeps ownership and can
    /// re-use it (e.g. toggling a Send bar and a Recording bar). The footer that is set when this
    /// group is disposed is disposed with it.
    /// </summary>
    public Control? Footer
    {
        get => _footer;
        set
        {
            if (ReferenceEquals(_footer, value))
                return;
            if (_footer is not null)
                Detach(_footer); // caller retains ownership of the replaced footer (not disposed)
            _footer = value;
            if (_footer is not null)
                Add(_footer);
            RequestHostLayout();
            Invalidate();
        }
    }

    public string Value
    {
        get => _input.Text;
        set => _input.Text = value;
    }

    public event Action<string>? TextChanged;
    public event Action? Submitted
    {
        add => _input.Submitted += value;
        remove => _input.Submitted -= value;
    }

    public void Focus() => _input.Focus();

    private void OnInputFocusGained()
    {
        _focusWithin = true;
        InvalidateBoxStyle(animate: false);
    }

    private void OnInputFocusLost()
    {
        _focusWithin = false;
        InvalidateBoxStyle(animate: false);
    }

    private const int Border = 1;
    private static int Pad => Tokens.SpacingSm;

    private int FooterBandHeight(int innerWidth)
    {
        if (_footer is null)
            return 0;
        int contentH = _footer.Measure(new Size(Math.Max(0, innerWidth - 2 * Pad), int.MaxValue)).Height;
        int divider = ShowFooterDivider ? 1 : 0;
        return contentH + 2 * Pad + divider;
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // Mirror TextBox's input chrome, but keyed on focus-WITHIN (the inner field) and the group's
        // own hover/error, so a bare InputGroup is visually identical to a Textarea.
        var borderColor =
            HasError ? Tokens.Destructive.Base
            : _focusWithin ? Tokens.Primary.Base
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        // §6/TI-6: the halo is keyboard-only, keyed off the inner field's ring state;
        // destructive-tinted while invalid.
        FocusRing? ring = _input.IsFocusVisible ? FocusRing.Halo(Tokens, HasError ? Tokens.Destructive : null) : null;
        return new BoxStyle
        {
            Background = Tokens.SurfaceSunken,
            FieldEdge = WindowsAppearance.Edge(Enabled, _focusWithin, HasError),
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = ring,
            ClipChildren = true,
        };
    }

    public override Size MeasureOverride(Size available)
    {
        int w = HasExplicitWidth ? AuthoredWidth : Math.Min(420, available.Width);
        if (HasExplicitHeight)
            return new Size(w, AuthoredHeight);
        int innerW = Math.Max(0, w - 2 * Border);
        int inputH = _input.Measure(new Size(innerW, available.Height)).Height;
        return new Size(w, inputH + FooterBandHeight(innerW) + 2 * Border);
    }

    public override void PerformLayout()
    {
        if (IsVisualNode ? (Width <= 0 || Height <= 0) : Handle == IntPtr.Zero)
            return;

        int innerW = Width - 2 * Border;
        int band = FooterBandHeight(innerW);
        int inputH = Math.Max(0, Height - 2 * Border - band);

        _input.ArrangeOverride(new Rectangle(Border, Border, innerW, inputH));

        if (_footer is not null)
        {
            int contentH = band - 2 * Pad - (ShowFooterDivider ? 1 : 0);
            int fy = Height - Border - Pad - contentH;
            _footer.ArrangeOverride(new Rectangle(Border + Pad, fy, Math.Max(0, innerW - 2 * Pad), contentH));
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_footer is null || !ShowFooterDivider)
            return;
        // `contentArea` is already the border-inset content box (the renderer's ComputeContentArea), so the
        // band/divider geometry must NOT subtract the border again — contentArea.X already equals Border.
        int band = FooterBandHeight(contentArea.Width);
        float y = contentArea.Bottom - band; // top edge of the footer band
        ThemeRenderer.DrawDivider(ctx, contentArea.X + Pad, y, contentArea.Right - Pad, y);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        // Click anywhere that isn't the footer focuses the text (composer feel).
        if (button == MouseButton.Left && (_footer is null || !Contains(_footer, x, y)))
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

    private static bool Contains(Control c, int x, int y) => x >= c.X && x < c.X + c.Width && y >= c.Y && y < c.Y + c.Height;

    internal void SetFocusWithinForTest(bool on)
    {
        _focusWithin = on;
        InvalidateBoxStyle(animate: false);
    }
}
