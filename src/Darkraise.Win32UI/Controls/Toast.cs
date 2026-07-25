namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Window-scoped, auto-dismissing notification. Shown INSIDE the owner <see cref="Window"/>'s client
/// area (bottom-right by default), clipped to and moving with the window — an in-tree overlay like
/// <see cref="ModalDialog"/>/<see cref="Drawer"/>. Hosts a shared <see cref="NotificationCard"/> so it
/// supports rich content; for a screen-scoped, OS-corner notification use <see cref="NotificationBanner"/>.
/// </summary>
public class Toast : ContainerControl, IFrameTickable, IVisualEffect
{
    private static readonly List<Toast> _active = [];

    private const int Margin = 12; // inset from the client edge

    // feedback.md Toast: stacked toasts sit SpacingSm apart.
    private static int Gap => ThemeManager.Current.SpacingSm;
    private const float SlideDistance = 28f;

    private readonly NotificationCard _card = new();
    private TimeSpan _duration = TimeSpan.FromSeconds(4);
    private float _animProgress; // 0 = hidden, 1 = shown
    private float _animTarget = 1f;
    private bool _animRegistered;
    private bool _leaving;
    private float _elapsedMs;
    private int _stackOffset;
    private NotificationPosition _position = DefaultPosition;

    /// <summary>
    /// The corner every new toast uses when its <c>Show(..., position)</c> argument is omitted. Set once at
    /// app startup (e.g. <c>Toast.DefaultPosition = NotificationPosition.TopRight;</c>); a per-message
    /// <c>position</c> still overrides it.
    /// </summary>
    public static NotificationPosition DefaultPosition { get; set; } = NotificationPosition.BottomRight;

    /// <summary>Enter duration — the §7 dialog/drawer/toast tempo, read live from the active theme.</summary>
    private float OpenMs => Tokens.MotionExpressiveMs;

    /// <summary>Exit duration — the §7 60% rule against <see cref="OpenMs"/>, with an accelerating (ease-in) curve.</summary>
    private float CloseMs => Tokens.MotionExpressiveMs * Tokens.MotionExitFactor;

    private float Eased => OverlayMotion.Ease(_animProgress, !_leaving);

    internal float OpenMsForTest => OpenMs;

    internal float CloseMsForTest => CloseMs;

    private Toast()
    {
        UsesBoxModel = true;
        IsHitTestVisible = false; // pass clicks through to the app; only the card child catches them
        Opacity = 0f; // fades in via the frame tick
        _card.CloseRequested += BeginLeave;
        Add(_card);
    }

    /// <summary>The hosted card — set its <see cref="NotificationCard.Content"/> etc. for rich content.</summary>
    public NotificationCard Card => _card;

    public TimeSpan Duration
    {
        get => _duration;
        set => _duration = value;
    }

    /// <summary>Which corner of the owner window this toast anchors to and stacks from.</summary>
    public NotificationPosition Position
    {
        get => _position;
        set
        {
            if (_position == value)
                return;
            _position = value;
            if (OwnerWindow is { } owner)
                PositionToasts(owner);
        }
    }

    // ── Show API (window-scoped; requires an owner window) ──

    public static Toast? Show(
        Window? owner,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) =>
        ShowCore(
            owner,
            c =>
            {
                c.Variant = variant;
                c.Message = message;
                c.ShowClose = showClose;
                c.VariantBorder = variantBorder;
            },
            duration,
            position
        );

    public static Toast? Show(
        Window? owner,
        string title,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) =>
        ShowCore(
            owner,
            c =>
            {
                c.Variant = variant;
                c.Title = title;
                c.Message = message;
                c.ShowClose = showClose;
                c.VariantBorder = variantBorder;
            },
            duration,
            position
        );

    /// <summary>Show a toast with arbitrary rich content.</summary>
    public static Toast? Show(
        Window? owner,
        Control content,
        SemanticVariant variant = SemanticVariant.Default,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) =>
        ShowCore(
            owner,
            c =>
            {
                c.Variant = variant;
                c.Content = content;
                c.ShowClose = showClose;
                c.VariantBorder = variantBorder;
            },
            duration,
            position
        );

    /// <summary>Convenience: resolve the owner window from any control inside it.</summary>
    public static Toast? Show(
        Control owner,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) => Show(owner.OwnerWindow, message, variant, duration, showClose, variantBorder, position);

    public static Toast? Show(
        Control owner,
        string title,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) => Show(owner.OwnerWindow, title, message, variant, duration, showClose, variantBorder, position);

    public static Toast? Show(
        Control owner,
        Control content,
        SemanticVariant variant = SemanticVariant.Default,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false,
        NotificationPosition? position = null
    ) => Show(owner.OwnerWindow, content, variant, duration, showClose, variantBorder, position);

    private static Toast? ShowCore(
        Window? owner,
        Action<NotificationCard> configure,
        TimeSpan? duration,
        NotificationPosition? position
    )
    {
        if (owner is null)
            return null; // window-scoped toast needs a window
        var toast = new Toast { _duration = duration ?? TimeSpan.FromSeconds(4), _position = position ?? DefaultPosition };
        configure(toast._card);
        // A persistent toast (no auto-dismiss) must stay closable — force the close button on
        // regardless of the caller's showClose, so it can never become a stuck, un-dismissable toast.
        if (toast._duration <= TimeSpan.Zero)
            toast._card.ShowClose = true;
        _active.Add(toast);
        owner.Add(toast); // appended last → paints on top; propagates OwnerWindow + visual-node mode
        PositionToasts(owner);
        toast.StartAnim();
        return toast;
    }

    /// <summary>Dismiss this toast (animated leave).</summary>
    public void Dismiss() => BeginLeave();

    // ── Stacking ──

    private static void PositionToasts(Window owner)
    {
        // Stack each corner independently: a toast's offset is the running distance from its own corner.
        var offsets = new Dictionary<NotificationPosition, int>();
        foreach (var t in _active)
        {
            if (t.OwnerWindow != owner)
                continue;
            int off = offsets.TryGetValue(t._position, out var o) ? o : Margin;
            t._stackOffset = off;
            int cardH = t._card.Measure(new Size(t._card.Width, int.MaxValue)).Height;
            offsets[t._position] = off + cardH + Gap;
            t.PerformLayout();
            t.Invalidate();
        }
    }

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        int cardW = Math.Max(120, Math.Min(NotificationCard.DefaultWidth, Width - 2 * Margin));
        _card.Width = cardW;
        int cardH = _card.Measure(new Size(cardW, Height)).Height;
        var (cx, cy) = NotificationLayout.Place(_position, Width, Height, cardW, cardH, Margin, _stackOffset);
        _card.ArrangeOverride(new Rectangle(cx, cy, cardW, cardH));
    }

    // ── Animation (owner-window FrameScheduler) ──

    private void StartAnim()
    {
        if (OwnerWindow?.FrameScheduler is { } fs && !_animRegistered)
        {
            fs.RegisterContinuous(this);
            _animRegistered = true;
        }
        else if (OwnerWindow?.FrameScheduler is null)
        {
            // No scheduler (e.g. a window not yet shown / headless): snap to shown. With no frame
            // tick, _elapsedMs never accumulates, so dismiss synchronously rather than leaking a
            // toast that can never auto-dismiss.
            _animProgress = 1f;
            Opacity = 1f;
            if (!_leaving && _duration > TimeSpan.Zero)
                DismissNow();
        }
    }

    private void StopAnim()
    {
        if (_animRegistered)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            _animRegistered = false;
        }
    }

    private void BeginLeave()
    {
        if (_leaving)
            return;
        _leaving = true;
        _animTarget = 0f;
        if (OwnerWindow?.FrameScheduler is not null)
            StartAnim();
        else
            DismissNow();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float dur = _leaving ? CloseMs : OpenMs;
        float step = deltaMs / MathF.Max(dur, 1f);
        if (_animProgress < _animTarget)
            _animProgress = MathF.Min(_animTarget, _animProgress + step);
        else if (_animProgress > _animTarget)
            _animProgress = MathF.Max(_animTarget, _animProgress - step);

        Opacity = Eased;

        if (!_leaving && _animProgress >= 1f && _duration > TimeSpan.Zero)
        {
            _elapsedMs += deltaMs;
            if (_elapsedMs >= (float)_duration.TotalMilliseconds)
                BeginLeave();
        }

        if (_leaving && _animProgress <= 0f)
            DismissNow();
    }

    private void DismissNow()
    {
        StopAnim();
        var owner = OwnerWindow;
        _active.Remove(this);
        owner?.Remove(this); // disposes this toast + its card
        if (owner is not null)
            PositionToasts(owner); // reflow the survivors up
    }

    // ── IVisualEffect — node opacity fades; the card slides in from its anchored horizontal edge ──

    float IVisualEffect.EffectOpacity => 1f;

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        if (_animProgress >= 0.999f)
            return;
        // Slide in from the left for left-anchored corners, from the right otherwise.
        float dir = NotificationLayout.IsLeft(_position) ? -1f : 1f;
        ctx.Translate(dir * (1f - Eased) * SlideDistance, 0f);
    }

    bool IVisualEffect.ClipToBounds => false;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    protected override void OnDisposing()
    {
        StopAnim();
        _active.Remove(this);
        base.OnDisposing();
    }

    internal static int ActiveCountForTest => _active.Count;
}
