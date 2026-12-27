namespace Darkraise.Win32UI.Controls;

using System;
using System.Globalization;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Masked, typing-first date entry (docs/win32ui/design/date-time.md §DateInput) — a single
/// bordered field with day/month/year segments derived from the active culture's short-date
/// pattern. Hosts a <see cref="SegmentedDateTimeField"/> child that owns focus, keyboard, and
/// per-segment paint; this wrapper owns only the outer chrome (border/background/focus ring),
/// the same split <see cref="NumberInput"/> uses for its Flat <see cref="TextBox"/> field.
/// Replaces the earlier free-text <see cref="TextBox"/> subclass (DR-22, DR-30) — free text is
/// exactly what a masked field forbids, so <c>Text</c>/<c>Placeholder</c>/<c>IsReadOnly</c> are
/// gone; the placeholder is always the pattern itself.
/// </summary>
public class DateInput : Panel
{
    private readonly SegmentedDateTimeField _field;
    private bool _hasErrorOverride;
    private DateOnly? _lastRaisedValue;
    private CultureInfo? _culture;

    public DateInput()
    {
        UsesBoxModel = true;
        Padding = Padding.Zero;

        _field = new SegmentedDateTimeField();
        _field.SetPattern(CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern);
        _field.SegmentsChanged += OnFieldSegmentsChanged;
        _field.FocusGained += OnFieldFocusChanged;
        _field.FocusLost += OnFieldFocusChanged;
        _field.FocusVisibleChanged += OnFieldFocusChanged;
        _field.MouseEntered += OnFieldHoverChanged;
        _field.MouseExited += OnFieldHoverChanged;
        Add(_field);
    }

    /// <summary>Composed value — null until every segment is filled with a calendar-valid date
    /// inside [<see cref="MinDate"/>,<see cref="MaxDate"/>] (never-coerce rule: an out-of-range or
    /// calendar-invalid typed entry leaves this null and sets <see cref="HasError"/> instead of
    /// returning a value the field itself flags as wrong). Setting a value decomposes it into
    /// segments; setting null clears the field.</summary>
    public DateOnly? Value
    {
        get => _field.TryComposeDate(out var d) ? d : null;
        set
        {
            if (value is { } d)
                _field.SetDate(d);
            else
                _field.Clear();
        }
    }

    public DateOnly? MinDate
    {
        get => _field.MinDate;
        set => _field.MinDate = value;
    }

    public DateOnly? MaxDate
    {
        get => _field.MaxDate;
        set => _field.MaxDate = value;
    }

    /// <summary>Overrides the current culture used to derive the segment pattern. Setting this
    /// re-derives the pattern and invalidates whatever was typed (segments are wiped) — the
    /// design doc's "Culture ... invalidates" rule.</summary>
    public CultureInfo? Culture
    {
        get => _culture;
        set
        {
            if (Equals(_culture, value))
                return;
            _culture = value;
            _field.SetPattern((value ?? CultureInfo.CurrentCulture).DateTimeFormat.ShortDatePattern);
        }
    }

    /// <summary>Derived (any segment calendar-invalid or out of [MinDate,MaxDate]) OR-ed with this
    /// externally settable override — e.g. a form's server-side validation. The Field wrapper
    /// renders the 12px error message; this control only exposes the flag.</summary>
    public bool HasError
    {
        get => _hasErrorOverride || _field.HasError;
        set
        {
            if (_hasErrorOverride == value)
                return;
            _hasErrorOverride = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>Fires only when the composed value actually changes (a "committed compose
    /// transition") — never on every keystroke.</summary>
    public event Action<DateOnly?>? ValueChanged;

    public void Focus() => _field.Focus();

    private void OnFieldSegmentsChanged()
    {
        var composed = _field.TryComposeDate(out var d) ? d : (DateOnly?)null;
        InvalidateBoxStyle(animate: false);
        if (composed != _lastRaisedValue)
        {
            _lastRaisedValue = composed;
            ValueChanged?.Invoke(composed);
        }
    }

    // Focus reads instantly (matches TextBox/NumberInput); hover fades through the §7 tempo.
    private void OnFieldFocusChanged() => InvalidateBoxStyle(animate: false);

    private void OnFieldHoverChanged() => InvalidateBoxStyle();

    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        bool error = HasError;
        var borderColor =
            error ? Tokens.Destructive.Base
            : _field.IsFocusVisible ? Tokens.BorderFocus
            : _field.IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;

        FocusRing? ring = null;
        if (_field.IsFocusVisible)
        {
            ring = error
                ? new FocusRing(
                    Tokens.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)),
                    ThemeTokens.FocusHaloWidth,
                    2f,
                    Tokens.Destructive.Base
                )
                : FocusRing.Default(Tokens);
        }

        return new BoxStyle
        {
            Background = Tokens.SurfaceBase,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = ring,
        };
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        // Enabled isn't virtual — this layout pass is the sync point (same as NumberInput).
        _field.Enabled = Enabled;
        base.ArrangeOverride(bounds);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    // ── Test seams (HWND-free — mirrors the engine's *ForTest surface) ──

    internal SegmentedDateTimeField FieldForTest => _field;
}
