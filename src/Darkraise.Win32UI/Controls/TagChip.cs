namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A single removable tag pill hosted inside <see cref="TagsInput"/>'s flow well — a real layout
/// participant (not a paint-only rect list, unlike <see cref="MultiSelect"/>'s tags) so its own
/// <see cref="OnMouseUp"/> owns the X hit-zone and its own <see cref="Control.Opacity"/> drives the Pop
/// enter / fade-out exit motion. Internal: the contract's chip recipe is TagsInput's private rendering
/// detail, not a public control (a public Chip is a Phase-8 note).
/// </summary>
internal sealed class TagChip : Control, IFrameTickable
{
    private const int MaxLabelChars = 24;
    private const float GlyphSize = 16f;

    public TagChip(string label)
    {
        Label = label;
        UsesBoxModel = true;
        Focusable = false; // decision 3: chips are never focusable — TagsInput renders selection as an index
    }

    public string Label { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            InvalidateBoxStyle(animate: false); // a selection indicator snaps, like Control.IsFocused
        }
    }
    private bool _isSelected;

    public bool IsInvalid
    {
        get => _isInvalid;
        set
        {
            if (_isInvalid == value)
                return;
            _isInvalid = value;
            InvalidateBoxStyle(animate: false);
        }
    }
    private bool _isInvalid;

    /// <summary>Raised when the user clicks the 16px X glyph (pointer path; Backspace/Delete is the
    /// keyboard path — <see cref="TagsInput"/> removes a keyboard-selected chip directly).</summary>
    public event Action? RemoveRequested;

    /// <summary>Test seam: invoke <see cref="RemoveRequested"/> directly, mirroring
    /// <see cref="TextBox.RaiseSubmittedForTest"/> — exercises a subscriber without simulating the X
    /// hit-zone's exact pixel geometry.</summary>
    internal void RequestRemoveForTest() => RemoveRequested?.Invoke();

    // ── Motion (decision 1 / text-input.md "Motion"): Pop enter, 90ms fade-out exit, and a one-shot
    // duplicate pulse share a single elapsed-ms state machine and one FrameScheduler registration. ──

    private enum Motion
    {
        None,
        Entering,
        Exiting,
        Pulsing,
    }

    private Motion _motion = Motion.None;
    private float _elapsedMs;
    private Action? _onExitSettled;
    private bool _pulseActive;
    private bool _enterArmed = true;

    // Cached at RegisterContinuous time, not re-derived from OwnerWindow when unregistering —
    // ContainerControl.DisposeTree clears OwnerWindow to null BEFORE calling Dispose(), so a disposal
    // mid-animation would otherwise leave this chip's registration dangling in the scheduler
    // (CheckBox.TickScheduler precedent).

    /// <summary>Start the Pop enter (fade 0→1 via <see cref="Control.Opacity"/>) the moment this chip is
    /// first arranged into a live window; a no-op without a scheduler (headless/no OwnerWindow) or under
    /// reduced motion — both snap straight to the settled state instead of latching a tick with nothing
    /// to drive it (mirrors CheckBox.StartAnimation's "no frame source" branch).</summary>
    private void BeginEnter()
    {
        var scheduler = OwnerWindow?.FrameScheduler;
        if (scheduler is null || ThemeTokens.MotionStateMs <= 0f)
        {
            Opacity = 1f;
            return;
        }
        Opacity = 0f;
        _elapsedMs = 0f;
        _motion = Motion.Entering;
        TickScheduler = scheduler;
        scheduler.RegisterContinuous(this);
    }

    /// <summary>Start the 90ms fade-out; <paramref name="onSettled"/> fires once — synchronously when
    /// headless/reduced-motion, otherwise on the settling frame tick — TagsInput's cue to detach the
    /// chip and reflow (instant reflow: neighbors never tween position, decision 1).</summary>
    public void BeginExit(Action onSettled)
    {
        _motion = Motion.None; // cancel any in-flight enter/pulse — exit wins
        var scheduler = OwnerWindow?.FrameScheduler;
        float duration = ThemeTokens.MotionStateMs * ThemeTokens.MotionExitFactor;
        if (scheduler is null || duration <= 0f)
        {
            onSettled();
            return;
        }
        Opacity = 1f;
        _onExitSettled = onSettled;
        _elapsedMs = 0f;
        _motion = Motion.Exiting;
        TickScheduler = scheduler;
        scheduler.RegisterContinuous(this);
    }

    /// <summary>decision 4: a one-shot BorderHover outline flash on an existing chip when the user
    /// commits a duplicate value — <c>MotionStateMs</c> tempo. A no-op mid Entering/Exiting motion (a
    /// chip still popping in or fading out is never the "existing" chip a dupe pulses). Unlike
    /// <see cref="BeginEnter"/>/<see cref="BeginExit"/> — whose settled state is the SAME value they'd
    /// converge to anyway, so snapping there when headless loses nothing — a pulse has no distinct
    /// endpoint besides rest, so it stays visibly active until something actually ticks it (a real
    /// scheduler, or <see cref="TickForTest"/>); it never self-reverts within this call.</summary>
    public void PulseDuplicate()
    {
        if (_motion is Motion.Entering or Motion.Exiting)
            return;
        _pulseActive = true;
        _elapsedMs = 0f;
        _motion = Motion.Pulsing;
        InvalidateBoxStyle(animate: false);
        // Unlike BeginEnter/BeginExit's headless shortcut, register whenever a scheduler exists even
        // under reduced motion (ThemeTokens.MotionStateMs <= 0) — TickPulse then settles on the very first
        // real tick "for free" (CheckBox's precedent), rather than skipping the flash outright.
        if (OwnerWindow?.FrameScheduler is { } scheduler)
        {
            TickScheduler = scheduler;
            scheduler.RegisterContinuous(this);
        }
    }

    internal bool IsPulsingForTest => _pulseActive;
    internal bool IsAnimatingForTest => _motion != Motion.None;
    internal float OpacityForTest => Opacity;

    internal void TickForTest(float deltaMs) => OnFrameTickCore(deltaMs);

    void IFrameTickable.OnFrameTick(float deltaMs) => OnFrameTickCore(deltaMs);

    private void OnFrameTickCore(float deltaMs)
    {
        switch (_motion)
        {
            case Motion.Entering:
                TickEnter(deltaMs);
                break;
            case Motion.Exiting:
                TickExit(deltaMs);
                break;
            case Motion.Pulsing:
                TickPulse(deltaMs);
                break;
        }
    }

    private void TickEnter(float deltaMs)
    {
        _elapsedMs += deltaMs;
        float duration = ThemeTokens.MotionStateMs;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _elapsedMs / duration);
        Opacity = Easing.Entrance(raw);
        if (raw >= 1f)
        {
            Opacity = 1f;
            Settle();
        }
    }

    private void TickExit(float deltaMs)
    {
        _elapsedMs += deltaMs;
        float duration = ThemeTokens.MotionStateMs * ThemeTokens.MotionExitFactor;
        float raw = duration <= 0f ? 1f : MathF.Min(1f, _elapsedMs / duration);
        Opacity = 1f - Easing.Exit(raw);
        if (raw >= 1f)
        {
            Opacity = 0f;
            Settle();
            var onSettled = _onExitSettled;
            _onExitSettled = null;
            onSettled?.Invoke();
        }
    }

    private void TickPulse(float deltaMs)
    {
        _elapsedMs += deltaMs;
        if (_elapsedMs < ThemeTokens.MotionStateMs)
            return;
        _pulseActive = false;
        InvalidateBoxStyle(animate: false);
        Settle();
    }

    private void Settle()
    {
        _motion = Motion.None;
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (_enterArmed)
        {
            _enterArmed = false;

            // Chips already present when an overlay opens arrange during the overlay's own enter.
            // Fading each one in there stutters against the container's single fade, so they settle
            // instead; a chip the user commits into an already-open overlay still pops in.
            if (IsInsideEnteringOverlay())
                Opacity = 1f;
            else
                BeginEnter();
        }
    }

    protected override void OnDisposing()
    {
        Settle();
        base.OnDisposing();
    }

    // ── Geometry ──

    private float _maxLabelWidthCache = -1f;

    private float MaxLabelTextWidth
    {
        get
        {
            if (_maxLabelWidthCache < 0f)
                _maxLabelWidthCache = ThemeRenderer.MeasureText(new string('n', MaxLabelChars), Tokens.FontSizeSm).Width;
            return _maxLabelWidthCache;
        }
    }

    /// <summary>Normal leading inset is pure padding; an invalid chip replaces it with the leading
    /// circle-alert glyph (decision 1) so the label starts after the glyph instead of blank padding.</summary>
    private float LeadingInset => IsInvalid ? Tokens.SpacingXs + GlyphSize + Tokens.SpacingXs : Tokens.SpacingSm;

    public override Size MeasureOverride(Size available)
    {
        float labelWidth = MathF.Min(ThemeRenderer.MeasureText(Label, Tokens.FontSizeSm).Width, MaxLabelTextWidth);
        float w = LeadingInset + labelWidth + Tokens.SpacingXs + GlyphSize + Tokens.SpacingSm;
        return new Size((int)MathF.Ceiling(w), Tokens.CellSm);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _maxLabelWidthCache = -1f;
        RequestHostLayout();
    }

    // ── Box style (contract's chip recipe table) ──

    protected override BoxStyle ComputeBoxStyle()
    {
        // Fill: the invalid identity is sticky (Destructive 14% + the circle-alert glyph), the
        // keyboard selection tints SelectionFill, otherwise host-relative hover/press steps
        // (§3.1/§6) over the chip's own Surface2 rest fill: hover must clear BOTH the host and
        // the rest fill, press one step further.
        Color fill =
            IsInvalid ? Tokens.Destructive.Base.WithAlpha(36)
            : IsSelected ? Tokens.SelectionFill
            : IsPressed ? Tokens.PressStepFor(HostSurface, SurfaceLevel.Surface2)
            : IsHovered ? Tokens.HoverStepFor(HostSurface, SurfaceLevel.Surface2)
            : Tokens.Surface2;

        // Border, most-transient first: the duplicate pulse must stay visible on an invalid chip
        // (re-committing a rejected value is otherwise silent — TagsInput.CommitTag dedups by chip
        // label), then the selection outline (§10: selection is never color-alone, and Backspace/
        // arrow selection lands on invalid chips to delete them), then the invalid stroke.
        Color? border =
            _pulseActive ? Tokens.BorderHover
            : IsSelected ? Tokens.BorderFocus
            : IsInvalid ? Tokens.Destructive.Base
            : null;

        return new BoxStyle
        {
            Background = fill,
            BorderColor = border,
            BorderWidth = border is null ? 0f : 1f,
            Radius = new CornerRadius(Tokens.RadiusSm),
        };
    }

    // ── Paint ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        float leading = LeadingInset;

        if (IsInvalid)
        {
            float gy = area.Y + (area.Height - GlyphSize) / 2f;
            IconPainter.Stroke(ctx, IconKind.CircleAlert, area.X + Tokens.SpacingXs, gy, GlyphSize, Tokens.Destructive.Base);
        }

        float labelX = area.X + leading;
        float maxLabelW = MathF.Max(
            0f,
            MathF.Min(MaxLabelTextWidth, area.Width - leading - Tokens.SpacingXs - GlyphSize - Tokens.SpacingSm)
        );
        ThemeRenderer.DrawText(
            ctx,
            Label,
            Tokens.Foreground,
            labelX,
            area.Y,
            maxLabelW,
            area.Height,
            Tokens.FontSizeSm,
            Tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1,
            trim: true
        );

        if (Enabled) // decision: "disabled ... chips lose their X"
        {
            var (gx, gy2, gs) = XGlyphRect(area);
            var glyphColor = IsHovered || IsPressed ? Tokens.Foreground : Tokens.ForegroundMuted;
            IconPainter.Stroke(ctx, IconKind.X, gx, gy2, gs, glyphColor);
        }
    }

    private static (float X, float Y, float Size) XGlyphRect(Rectangle area) =>
        (area.Right - Tokens.SpacingSm - GlyphSize, area.Y + (area.Height - GlyphSize) / 2f, GlyphSize);

    /// <summary>X hit-zone = a forgiving right-region strip in the chip's own bounds — the chip IS a
    /// control, so no parent-side rect list (decision 1), mirroring TextBox's clear-button hit test.</summary>
    private bool XZoneHit(int x, int y)
    {
        if (!Enabled)
            return false;
        float zoneLeft = Width - Tokens.SpacingSm - GlyphSize - Tokens.SpacingXs;
        return x >= zoneLeft && x <= Width && y >= 0 && y <= Height;
    }

    // InputRouter clears IsPressed BEFORE dispatching OnMouseUp (it belongs to the press-visual
    // contract, not the click contract), so removal can't gate on IsPressed there — it would always
    // read false. Instead these two flags — set at press and at release respectively — are combined
    // in OnClick, which the router fires only when a Left press and its matching release both landed
    // on this same armed control.
    private bool _armedInXZone;
    private bool _releasedInXZone;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;
        _armedInXZone = XZoneHit(x, y);
        if (_armedInXZone)
            IsPressed = true;
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        IsPressed = false;
        _releasedInXZone = XZoneHit(x, y);
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        if (_armedInXZone && _releasedInXZone)
            RemoveRequested?.Invoke();
        _armedInXZone = false;
        _releasedInXZone = false;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        IsPressed = false; // pointer left mid-press — cancel rather than fire on release elsewhere
    }

    /// <summary>Test seam: exercise the paint pass without a live message loop (Marquee/NumberInputStepper
    /// precedent).</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);
}
