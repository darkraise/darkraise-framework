namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// One-time-password / verification-code entry — mirrors the web template's
/// <c>&lt;InputOTP&gt;</c>. A single focusable control rendering <see cref="Length"/>
/// separated slots that each hold one character, drawn centered. Typing fills the next
/// empty slot and auto-advances; Backspace clears the last filled slot and steps back.
/// The active slot is always the first empty one (or the last when full), so focus can
/// never land on an intermediate slot past filled ones. A disabled control ignores input.
/// </summary>
public class InputOTP : Control
{
    private const int SlotW = 44;
    private const int SlotH = 52;
    private const int Gap = 8;
    private const int VkBack = 0x08;

    public InputOTP()
    {
        Focusable = true;
        Cursor = CursorType.IBeam;
    }

    private int _length = 6;

    /// <summary>Number of character slots.</summary>
    public int Length
    {
        get => _length;
        set
        {
            int v = System.Math.Max(1, value);
            if (_length == v)
                return;
            _length = v;
            if (_value.Length > _length)
                SetValue(_value[.._length]);
            RequestHostLayout();
            Invalidate();
        }
    }

    private string _value = "";

    /// <summary>Concatenated characters across all filled slots.</summary>
    public string Value
    {
        get => _value;
        set => SetValue(Sanitize(value));
    }

    /// <summary>Raised whenever <see cref="Value"/> changes through typing, backspace, or the setter.</summary>
    public event System.Action<string>? ValueChanged;

    /// <summary>Raised once the final slot is filled (value length reaches <see cref="Length"/>).</summary>
    public event System.Action<string>? Completed;

    private bool _numericOnly;

    /// <summary>When true, only ASCII digits (0-9) are accepted; other printable characters are ignored.</summary>
    public bool NumericOnly
    {
        get => _numericOnly;
        set
        {
            if (_numericOnly == value)
                return;
            _numericOnly = value;
            if (_numericOnly)
                SetValue(Sanitize(_value)); // drop any now-disallowed characters already entered
        }
    }

    // The slot the user is editing: the first empty one, or the last slot when full.
    // Derived from the (always gap-free) value, so focus can't sit on an intermediate
    // empty slot while later slots are filled.
    private int ActiveIndex => System.Math.Min(_value.Length, _length - 1);

    internal int ActiveSlotForTest => ActiveIndex;

    private string Sanitize(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return "";
        var sb = new System.Text.StringBuilder(_length);
        foreach (var c in raw)
        {
            if (sb.Length >= _length)
                break;
            if (IsAcceptable(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private bool IsAcceptable(char c) => !char.IsControl(c) && !char.IsWhiteSpace(c) && (!_numericOnly || char.IsAsciiDigit(c));

    private void SetValue(string next)
    {
        if (next == _value)
            return;
        _value = next;
        ValueChanged?.Invoke(_value);
        if (_value.Length == _length)
            Completed?.Invoke(_value);
        Invalidate();
    }

    // ── Input ──

    protected internal override void OnChar(char c)
    {
        if (!Enabled || _value.Length >= _length || !IsAcceptable(c))
            return;
        SetValue(_value + c); // append → ActiveIndex auto-advances to the next slot
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (!Enabled)
            return false;
        if (keyCode == VkBack && _value.Length > 0)
        {
            SetValue(_value[..^1]); // delete last → ActiveIndex steps back to the previous slot
            return true;
        }
        return false;
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        OwnerWindow?.RegisterCaretBlinker(this);
        Invalidate();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        OwnerWindow?.UnregisterCaretBlinker(this);
        Invalidate();
    }

    protected override void OnDisposing()
    {
        OwnerWindow?.UnregisterCaretBlinker(this);
        base.OnDisposing();
    }

    // ── Layout + paint ──

    public override Size MeasureOverride(Size available) => new(RowWidth, SlotH);

    private int RowWidth => _length * SlotW + System.Math.Max(_length - 1, 0) * Gap;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        int active = ActiveIndex;
        bool showActive = Enabled && IsFocused;

        // Centre the slot row within the control, and each slot vertically — so the row
        // stays centred even when a stretching parent makes the control wider/taller.
        float startX = contentArea.X + System.Math.Max(0, (contentArea.Width - RowWidth) / 2f);
        float top = contentArea.Y + System.Math.Max(0, (contentArea.Height - SlotH) / 2f);

        for (int i = 0; i < _length; i++)
        {
            float x = startX + i * (SlotW + Gap);
            bool slotActive = showActive && i == active;

            var border = slotActive ? Tokens.Primary.Base : Tokens.Border;
            float bw = slotActive ? 1.5f : 1f;
            ctx.FillRoundedRectWithBorder(x, top, SlotW, SlotH, Tokens.RadiusMd, Tokens.SurfaceSunken, border, bw);

            // §6/TI-6: keyboard focus adds the outside halo on the ACTIVE slot — the slot's own
            // accent border is the any-focus feedback, so the halo alone marks focus-visible.
            if (slotActive && IsFocusVisible)
                VisualTreeRenderer.PaintFocusRingAt(
                    ctx,
                    x,
                    top,
                    SlotW,
                    SlotH,
                    new CornerRadius(Tokens.RadiusMd),
                    FocusRing.Halo(Tokens),
                    Tokens.FocusHaloWidth
                );

            if (i < _value.Length)
            {
                var fg = Tokens.Foreground;
                Renderer.DrawText(
                    ctx,
                    _value[i].ToString(),
                    fg,
                    x,
                    top,
                    SlotW,
                    SlotH,
                    Tokens.FontSizeLg,
                    Tokens.FontWeightBold,
                    hAlign: 1, // centre the glyph in its slot
                    vAlign: 1
                );
            }
            else if (slotActive && (OwnerWindow?.CaretBlinkVisible ?? true))
            {
                // Blinking caret centred in the active (empty) slot.
                float cx = x + SlotW / 2f;
                float ch = SlotH * 0.45f;
                float cy = top + (SlotH - ch) / 2f;
                ctx.DrawLine(cx, cy, cx, cy + ch, Tokens.Foreground, 1.5f);
            }
        }
    }
}
