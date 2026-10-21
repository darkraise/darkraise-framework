namespace Darkraise.Win32UI.Controls;

using System;
using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>How a <see cref="FilterChip"/> responds to a click.</summary>
public enum FilterChipMode
{
    /// <summary>A click flips the chip between selected and unselected.</summary>
    Filter,

    /// <summary>Like <see cref="Filter"/>, with a trailing glyph that removes the chip.</summary>
    Removable,

    /// <summary>A one-shot action that never stays selected.</summary>
    Assist,

    /// <summary>A click selects the chip and never deselects it; a group keeps exactly one selected.</summary>
    Choice,

    /// <summary>A click opens <see cref="FilterChip.Menu"/>, or raises <see cref="Control.Click"/> without one.</summary>
    Dropdown,
}

/// <summary>
/// A standalone pill that toggles, removes or opens a filter facet in a filter bar. Selection uses the
/// 14% selection fill, a Primary border and a leading check, so it is never shown by colour alone.
/// </summary>
public sealed class FilterChip : Control, IFrameTickable
{
    private const float GlyphSize = 16f;

    private enum Motion
    {
        None,
        Entering,
        Exiting,
    }

    private string _text = "";
    private IconKind? _icon;
    private FilterChipMode _mode;
    private bool _isSelected;
    private int? _count;
    private bool _isBusy;
    private bool _dense;
    private DropdownMenu? _menu;

    private float _checkProgress;
    private float _checkElapsedMs;
    private bool _checkAnimating;
    private float _spinDegrees;
    private Motion _motion;
    private float _motionElapsedMs;
    private Action? _onExitSettled;
    private bool _pressOnRemove;
    private bool _removeHovered;

    /// <summary>Creates a focusable filter chip with an empty label.</summary>
    public FilterChip()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    /// <summary>The label, one or two words in sentence case.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>An optional 16px facet glyph shown in the leading slot.</summary>
    public IconKind? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>How a click is handled. Switching to assist or dropdown clears the selection.</summary>
    public FilterChipMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
                return;
            _mode = value;
            if (value is FilterChipMode.Assist or FilterChipMode.Dropdown)
                IsSelected = false;
            RequestHostLayout();
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>Whether the chip is on. Ignored for assist and dropdown chips.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && Mode is FilterChipMode.Assist or FilterChipMode.Dropdown)
                value = false;
            if (_isSelected == value)
                return;
            _isSelected = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
            BeginCheckFade();
            SelectedChanged?.Invoke();
        }
    }

    /// <summary>An optional count shown after the label on filter and choice chips.</summary>
    public int? Count
    {
        get => _count;
        set
        {
            if (_count == value)
                return;
            _count = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Swaps the leading slot to a spinner while an async facet loads; the chip stays interactive.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            SyncSpinnerTicks();
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The compact variant: <c>CellSm</c> height and no leading slot.</summary>
    public bool Dense
    {
        get => _dense;
        set
        {
            if (_dense == value)
                return;
            _dense = value;
            SyncSpinnerTicks();
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The menu a dropdown chip opens, anchored below the chip.</summary>
    public DropdownMenu? Menu
    {
        get => _menu;
        set
        {
            if (_menu is { } old && !ReferenceEquals(old, value) && ReferenceEquals(old.Target, this))
                old.Target = null;
            _menu = value;
            if (value is null)
                return;
            value.AttachTriggerEvents = false;
            value.Target = this;
            value.Placement = PopoverPlacement.BottomStart;
        }
    }

    /// <summary>Raised when <see cref="IsSelected"/> changes.</summary>
    public event Action? SelectedChanged;

    /// <summary>Raised when the remove glyph is clicked or Delete/Backspace is pressed on a removable chip.</summary>
    public event Action? RemoveRequested;

    /// <summary>Raised after <see cref="Control.Enabled"/> changes, so a single-selection group can move its tab stop.</summary>
    internal event Action? EnabledChanged;

    /// <inheritdoc />
    protected override void OnEnabledChanged()
    {
        base.OnEnabledChanged();
        EnabledChanged?.Invoke();
    }

    /// <inheritdoc />
    protected override bool ActivatesOnEnter => true;

    /// <inheritdoc />
    protected override bool ActivatesOnSpace => true;

    internal Rectangle RemoveGlyphRectForTest { get; private set; }
    internal bool PaintedCheckForTest { get; private set; }
    internal bool PaintedSpinnerForTest { get; private set; }

    internal void ActivateForTest() => Activate();

    internal void PaintContentForTest(IDrawingContext ctx) => OnPaintContent(ctx, new Rectangle(0, 0, Width, Height));

    private void Activate()
    {
        if (!Enabled)
            return;
        switch (Mode)
        {
            case FilterChipMode.Filter:
            case FilterChipMode.Removable:
                IsSelected = !IsSelected;
                base.OnClick();
                break;
            case FilterChipMode.Choice:
                IsSelected = true;
                base.OnClick();
                break;
            case FilterChipMode.Assist:
                base.OnClick();
                break;
            case FilterChipMode.Dropdown:
                if (Menu is { } menu)
                    menu.IsOpen = true;
                else
                    base.OnClick();
                break;
        }
    }

    protected internal override void OnClick()
    {
        if (_pressOnRemove)
        {
            _pressOnRemove = false;
            return;
        }
        Activate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (Mode == FilterChipMode.Removable && keyCode is VirtualKeys.Delete or VirtualKeys.Back)
        {
            if (Enabled)
                RemoveRequested?.Invoke();
            return true;
        }
        if (Mode == FilterChipMode.Dropdown && keyCode == VirtualKeys.AltDown)
        {
            Activate();
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left)
            _pressOnRemove = Mode == FilterChipMode.Removable && Enabled && RemoveGlyphHit(x, y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || !_pressOnRemove)
            return;
        if (RemoveGlyphHit(x, y))
            RemoveRequested?.Invoke();
        // A release off the chip raises no click for OnClick to consume the flag.
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            _pressOnRemove = false;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        SetRemoveHovered(Mode == FilterChipMode.Removable && Enabled && RemoveGlyphHit(x, y));
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        SetRemoveHovered(false);
    }

    private void SetRemoveHovered(bool value)
    {
        if (_removeHovered == value)
            return;
        _removeHovered = value;
        Invalidate();
    }

    private bool RemoveGlyphHit(int x, int y)
    {
        var g = Geometry();
        float top = (Height - GlyphSize) / 2f;
        return x >= g.GlyphX && x <= g.GlyphX + GlyphSize && y >= top && y <= top + GlyphSize;
    }

    internal void BeginEnter()
    {
        var scheduler = OwnerWindow?.FrameScheduler;
        if (scheduler is null || ThemeTokens.MotionMicroMs <= 0f)
        {
            Opacity = 1f;
            return;
        }
        Opacity = 0f;
        _motionElapsedMs = 0f;
        _motion = Motion.Entering;
        StartFrameTicks();
    }

    internal void BeginExit(Action onSettled)
    {
        _motion = Motion.None;
        var scheduler = OwnerWindow?.FrameScheduler;
        if (scheduler is null || ThemeTokens.MotionStateMs <= 0f)
        {
            onSettled();
            return;
        }
        Opacity = 1f;
        _onExitSettled = onSettled;
        _motionElapsedMs = 0f;
        _motion = Motion.Exiting;
        StartFrameTicks();
    }

    private void BeginCheckFade()
    {
        float target = _isSelected ? 1f : 0f;
        if (OwnerWindow?.FrameScheduler is null || ThemeTokens.MotionStateMs <= 0f)
        {
            _checkProgress = target;
            _checkAnimating = false;
            return;
        }
        _checkElapsedMs = 0f;
        _checkAnimating = true;
        StartFrameTicks();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_checkAnimating)
        {
            _checkElapsedMs += deltaMs;
            float duration = ThemeTokens.MotionStateMs;
            float raw = duration <= 0f ? 1f : MathF.Min(1f, _checkElapsedMs / duration);
            float eased = Easing.Entrance(raw);
            _checkProgress = _isSelected ? eased : 1f - eased;
            if (raw >= 1f)
            {
                _checkProgress = _isSelected ? 1f : 0f;
                _checkAnimating = false;
            }
            Invalidate();
        }

        if (_motion == Motion.Entering)
        {
            _motionElapsedMs += deltaMs;
            float duration = ThemeTokens.MotionMicroMs;
            float raw = duration <= 0f ? 1f : MathF.Min(1f, _motionElapsedMs / duration);
            Opacity = Easing.Entrance(raw);
            if (raw >= 1f)
            {
                Opacity = 1f;
                _motion = Motion.None;
            }
        }
        else if (_motion == Motion.Exiting)
        {
            _motionElapsedMs += deltaMs;
            float duration = ThemeTokens.MotionStateMs;
            float raw = duration <= 0f ? 1f : MathF.Min(1f, _motionElapsedMs / duration);
            Opacity = 1f - Easing.Exit(raw);
            if (raw >= 1f)
            {
                Opacity = 0f;
                _motion = Motion.None;
                var onSettled = _onExitSettled;
                _onExitSettled = null;
                SettleTicksIfIdle();
                onSettled?.Invoke();
                return;
            }
        }

        if (SpinnerActive)
        {
            _spinDegrees = (_spinDegrees + deltaMs * 0.36f) % 360f;
            Invalidate();
        }

        SettleTicksIfIdle();
    }

    private bool SpinnerActive => IsBusy && !Dense;

    private void SyncSpinnerTicks()
    {
        if (SpinnerActive)
            StartFrameTicks();
        else
            SettleTicksIfIdle();
    }

    private void SettleTicksIfIdle()
    {
        if (!_checkAnimating && _motion == Motion.None && !SpinnerActive)
            StopFrameTicks();
    }

    protected override void OnDisposing()
    {
        StopFrameTicks();
        base.OnDisposing();
    }

    private readonly record struct ChipGeometry(
        float Width,
        float Height,
        float LeadingX,
        bool HasLeading,
        float LabelX,
        float LabelWidth,
        float CountX,
        float CountWidth,
        float GlyphX,
        bool HasGlyph
    );

    private ChipGeometry Geometry()
    {
        float height = Dense ? Tokens.CellSm : Tokens.Cell;
        float pad = Tokens.SpacingSm;
        float gap = Tokens.SpacingXs;
        bool hasLeading =
            !Dense
            && (IsBusy || Icon is not null || Mode is FilterChipMode.Filter or FilterChipMode.Removable or FilterChipMode.Choice);

        float x = pad;
        float leadingX = x;
        if (hasLeading)
            x += GlyphSize + gap;

        float labelWidth = ThemeRenderer.MeasureText(Text, Tokens.FontSizeMd).Width;
        float labelX = x;
        x += labelWidth;

        float countX = 0f;
        float countWidth = 0f;
        if (Mode is FilterChipMode.Filter or FilterChipMode.Choice && Count is { } count)
        {
            countWidth = ThemeRenderer.MeasureText(count.ToString(CultureInfo.CurrentCulture), Tokens.FontSizeMd).Width;
            countX = x + gap;
            x = countX + countWidth;
        }

        float glyphX = 0f;
        bool hasGlyph = Mode is FilterChipMode.Removable or FilterChipMode.Dropdown;
        if (hasGlyph)
        {
            glyphX = x + gap;
            x = glyphX + GlyphSize;
        }

        return new ChipGeometry(x + pad, height, leadingX, hasLeading, labelX, labelWidth, countX, countWidth, glyphX, hasGlyph);
    }

    /// <inheritdoc />
    public override Size MeasureOverride(Size available)
    {
        var g = Geometry();
        int w = HasExplicitWidth ? AuthoredWidth : (int)MathF.Ceiling(g.Width);
        int h = HasExplicitHeight ? AuthoredHeight : (int)g.Height;
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        RequestHostLayout();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        Color fill =
            IsPressed ? Tokens.PressStepFor(HostSurface)
            : IsHovered ? Tokens.HoverStepFor(HostSurface)
            : Color.Transparent;

        Color border =
            !Enabled ? Tokens.BorderSubtle
            : IsSelected ? Tokens.Primary.Base
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;

        return new BoxStyle
        {
            Background = fill,
            BorderColor = border,
            BorderWidth = 1f,
            Radius = new CornerRadius(ThemeTokens.RadiusPill),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var g = Geometry();
        float h = contentArea.Height;
        float iconY = contentArea.Y + (h - GlyphSize) / 2f;

        if (IsSelected)
            ctx.FillRoundedRect(1, 1, Width - 2, Height - 2, (Height - 2) / 2f, Tokens.SelectionFill);

        PaintedCheckForTest = false;
        PaintedSpinnerForTest = false;
        if (g.HasLeading)
        {
            float lx = contentArea.X + g.LeadingX;
            bool checkMode = Mode is FilterChipMode.Filter or FilterChipMode.Removable or FilterChipMode.Choice;
            if (IsBusy)
            {
                IconPainter.Stroke(
                    ctx,
                    IconKind.LoaderCircle,
                    lx,
                    iconY,
                    GlyphSize,
                    Tokens.ForegroundMuted,
                    rotationDeg: _spinDegrees
                );
                PaintedSpinnerForTest = true;
            }
            else if (checkMode && (IsSelected || _checkProgress > 0f))
            {
                byte alpha = (byte)Math.Clamp(Tokens.Foreground.A * _checkProgress, 0f, 255f);
                IconPainter.Stroke(ctx, IconKind.Check, lx, iconY, GlyphSize, Tokens.Foreground.WithAlpha(alpha));
                PaintedCheckForTest = true;
            }
            else if (Icon is { } icon)
                IconPainter.Stroke(ctx, icon, lx, iconY, GlyphSize, Tokens.ForegroundMuted);
        }

        ThemeRenderer.DrawText(
            ctx,
            Text,
            Tokens.Foreground,
            contentArea.X + g.LabelX,
            contentArea.Y,
            g.LabelWidth,
            h,
            Tokens.FontSizeMd,
            hAlign: 0,
            vAlign: 1
        );

        if (g.CountWidth > 0f && Count is { } count)
        {
            ThemeRenderer.DrawText(
                ctx,
                count.ToString(CultureInfo.CurrentCulture),
                Tokens.ForegroundMuted,
                contentArea.X + g.CountX,
                contentArea.Y,
                g.CountWidth,
                h,
                Tokens.FontSizeMd,
                hAlign: 0,
                vAlign: 1
            );
        }

        if (!g.HasGlyph)
            return;

        float gx = contentArea.X + g.GlyphX;
        if (Mode == FilterChipMode.Removable)
        {
            RemoveGlyphRectForTest = new Rectangle((int)gx, (int)iconY, (int)GlyphSize, (int)GlyphSize);
            if (_removeHovered)
                ctx.FillRoundedRect(gx, iconY, GlyphSize, GlyphSize, GlyphSize / 2f, Tokens.Surface3);
            IconPainter.Stroke(ctx, IconKind.X, gx, iconY, GlyphSize, Tokens.ForegroundMuted);
        }
        else
            IconPainter.Stroke(ctx, IconKind.ChevronDown, gx, iconY, GlyphSize, Tokens.ForegroundMuted);
    }
}
