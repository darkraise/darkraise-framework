namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Window-scoped, auto-dismissing notification. Shown INSIDE the owner <see cref="Window"/>'s client
/// area (top-right by default), clipped to and moving with the window — an in-tree overlay like
/// <see cref="Dialog"/>/<see cref="Drawer"/>. Hosts a shared <see cref="NotificationCard"/> so it
/// supports rich content; for a screen-scoped, OS-corner notification use <see cref="NotificationBanner"/>.
/// </summary>
public class Toast : ContainerControl, IFrameTickable, IVisualEffect
{
    private static readonly List<Toast> _active = [];

    private const int Margin = 12; // inset from the client edge
    private const int Gap = 8; // between stacked toasts
    private const float SlideDistance = 28f;
    private const float OpenMs = 220f;
    private const float CloseMs = 180f;

    private readonly NotificationCard _card = new();
    private TimeSpan _duration = TimeSpan.FromSeconds(4);
    private float _animProgress; // 0 = hidden, 1 = shown
    private float _animTarget = 1f;
    private bool _animRegistered;
    private bool _leaving;
    private float _elapsedMs;
    private int _stackY;

    private float Eased => OverlayMotion.EaseOut(_animProgress);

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

    // ── Show API (window-scoped; requires an owner window) ──

    public static Toast? Show(
        Window? owner,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false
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
            duration
        );

    public static Toast? Show(
        Window? owner,
        string title,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false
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
            duration
        );

    /// <summary>Show a toast with arbitrary rich content.</summary>
    public static Toast? Show(
        Window? owner,
        Control content,
        SemanticVariant variant = SemanticVariant.Default,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false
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
            duration
        );

    /// <summary>Convenience: resolve the owner window from any control inside it.</summary>
    public static Toast? Show(
        Control owner,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false
    ) => Show(owner.OwnerWindow, message, variant, duration, showClose, variantBorder);

    public static Toast? Show(
        Control owner,
        string title,
        string message,
        SemanticVariant variant = SemanticVariant.Info,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false
    ) => Show(owner.OwnerWindow, title, message, variant, duration, showClose, variantBorder);

    public static Toast? Show(
        Control owner,
        Control content,
        SemanticVariant variant = SemanticVariant.Default,
        TimeSpan? duration = null,
        bool showClose = true,
        bool variantBorder = false
    ) => Show(owner.OwnerWindow, content, variant, duration, showClose, variantBorder);

    private static Toast? ShowCore(Window? owner, Action<NotificationCard> configure, TimeSpan? duration)
    {
        if (owner is null)
            return null; // window-scoped toast needs a window
        var toast = new Toast { _duration = duration ?? TimeSpan.FromSeconds(4) };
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
        int y = Margin;
        foreach (var t in _active)
        {
            if (t.OwnerWindow != owner)
                continue;
            t._stackY = y;
            int cardH = t._card.MeasureOverride(new Size(t._card.Width, int.MaxValue)).Height;
            y += cardH + Gap;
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
        int cardH = _card.MeasureOverride(new Size(cardW, Height)).Height;
        int cx = Width - cardW - Margin;
        _card.ArrangeOverride(new Rectangle(cx, _stackY, cardW, cardH));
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
        float step = deltaMs / dur;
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

    // ── IVisualEffect — node opacity fades; the card slides in from the right edge ──

    float IVisualEffect.EffectOpacity => 1f;

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        if (_animProgress >= 0.999f)
            return;
        ctx.Translate((1f - Eased) * SlideDistance, 0f);
    }

    bool IVisualEffect.ClipToBounds => false;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    protected override void OnDisposing()
    {
        StopAnim();
        _active.Remove(this);
        base.OnDisposing();
    }

    internal int StackYForTest => _stackY;

    internal static int ActiveCountForTest => _active.Count;
}
