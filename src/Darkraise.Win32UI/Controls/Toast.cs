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
public class Toast : ContainerControl, IQuietFrameTickable, IVisualEffect
{
    // A topmost child of whatever hosts it: nothing painted by a sibling subtree may composite over
    // it, so while this control is visible the renderer stops hoisting overlay decorations out of
    // any scope containing it, at any depth. Closed, it is invisible and imposes no such barrier.
    internal override bool IsTopmostOverlay => true;

    private static readonly List<Toast> _active = [];
    private static readonly Lock _activeGate = new();

    internal const int EdgeInset = 12; // inset from the client edge (shared with ToastStack)

    // feedback.md Toast: stacked toasts sit SpacingSm apart.
    private static int Gap => ThemeManager.Current.SpacingSm;
    private const float SlideDistance = 28f;

    private readonly NotificationCard _card = new();
    private TimeSpan _duration = TimeSpan.FromSeconds(4);
    private float _animProgress; // 0 = hidden, 1 = shown
    private float _animTarget = 1f;
    private bool _lastTickChangedVisuals = true;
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

    /// <summary>
    /// How toasts sharing one owner-window corner arrange themselves. The default
    /// <see cref="ToastStackBehavior.Expand"/> keeps the classic full-height run;
    /// <see cref="ToastStackBehavior.Stack"/> opts into the Sonner-style collapsed deck — newest card in
    /// front at the corner, older cards peeking behind it, hover to expand, auto-dismiss paused while
    /// hovered. Read once per <c>Show</c>: toasts keep the grouping they were shown under.
    /// </summary>
    public static ToastStackBehavior StackBehavior { get; set; } = ToastStackBehavior.Expand;

    /// <summary>The Sonner deck this toast belongs to, or null in <see cref="ToastStackBehavior.Expand"/> mode.</summary>
    internal ToastStack? Stack { get; set; }

    private float _stackVisualOffset;
    private float _stackScale = 1f;
    private float _stackOpacity = 1f;

    /// <summary>Enter duration — the §7 dialog/drawer/toast tempo, read live from the active theme.</summary>
    private static float OpenMs => ThemeTokens.MotionExpressiveMs;

    /// <summary>Exit duration — the §7 60% rule against <see cref="OpenMs"/>, with an accelerating (ease-in) curve.</summary>
    private static float CloseMs => ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor;

    private float Eased => OverlayMotion.Ease(_animProgress, !_leaving);

    internal static float OpenMsForTest => OpenMs;

    internal static float CloseMsForTest => CloseMs;

    private Toast()
    {
        UsesBoxModel = true;
        IsHitTestVisible = false; // pass clicks through to the app; only the card child catches them
        Opacity = 0f; // fades in via the frame tick
        _card.CloseRequested += BeginLeave;
        _card.HoverChanged += hovered => Stack?.OnMemberHoverChanged(hovered);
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
            if (Stack is not null && OwnerWindow is { } stackOwner)
            {
                // Decks are keyed on (window, corner): a corner change re-homes the toast.
                ToastStack.Detach(this);
                ToastStack.Adopt(this, stackOwner, value);
            }
            else if (OwnerWindow is { } owner)
            {
                PositionToasts(owner);
            }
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
        toast._card.ApplyPersistenceGuard(toast._duration);
        lock (_activeGate)
            _active.Add(toast);
        // Appended last → paints on top; propagates OwnerWindow + visual-node mode. Document order is
        // only half of it: IsTopmostOverlay stops the renderer hoisting an overlay decoration (a Badge
        // pill) out of a sibling subtree and over this toast, which paint order alone cannot prevent.
        owner.Add(toast);
        if (StackBehavior == ToastStackBehavior.Stack)
            ToastStack.Adopt(toast, owner, toast._position); // newest joins as the front card
        else
            PositionToasts(owner);
        toast.StartAnim();
        toast.Announce(string.Join(". ", new[] { toast._card.Title, toast._card.Message }.Where(text => text.Length > 0)));
        return toast;
    }

    /// <summary>Dismiss this toast (animated leave).</summary>
    public void Dismiss() => BeginLeave();

    // ── Stacking ──

    private static void PositionToasts(Window owner)
    {
        // Stack each corner independently: a toast's offset is the running distance from its own corner.
        var offsets = new Dictionary<NotificationPosition, int>();
        foreach (var t in ActiveSnapshot())
        {
            if (t.OwnerWindow != owner || t.Stack is not null)
                continue; // deck members lay out via their ToastStack, never this run
            int off = offsets.TryGetValue(t._position, out var o) ? o : EdgeInset;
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
        int cardW = Math.Max(120, Math.Min(NotificationCard.DefaultWidth, Width - 2 * EdgeInset));
        _card.Width = cardW;
        int cardH = _card.Measure(new Size(cardW, Height)).Height;
        var (cx, cy) = NotificationLayout.Place(_position, Width, Height, cardW, cardH, EdgeInset, _stackOffset);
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

    bool IQuietFrameTickable.LastTickChangedVisuals => _lastTickChangedVisuals;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float dur = _leaving ? CloseMs : OpenMs;
        float step = deltaMs / MathF.Max(dur, 1f);
        _lastTickChangedVisuals = _animProgress != _animTarget;
        if (_animProgress < _animTarget)
            _animProgress = MathF.Min(_animTarget, _animProgress + step);
        else if (_animProgress > _animTarget)
            _animProgress = MathF.Max(_animTarget, _animProgress - step);

        Opacity = Eased;

        if (!_leaving && _animProgress >= 1f)
        {
            // The dwell clock freezes while the deck is hovered (hover means reading).
            if (_duration > TimeSpan.Zero && Stack?.TimersPaused != true)
            {
                _elapsedMs += deltaMs;
                if (_elapsedMs >= (float)_duration.TotalMilliseconds)
                    BeginLeave();
            }
            else
            {
                // Settled with no clock to run (persistent, or suspended by the hovered deck):
                // release the frame tick — BeginLeave/ResumeDwell re-register on demand
                // (feedback.md D2D note: a settled toast must not keep a per-frame tick alive).
                StopAnim();
            }
        }

        if (_leaving && _animProgress <= 0f)
            DismissNow();
    }

    private void DismissNow()
    {
        StopAnim();
        var owner = OwnerWindow;
        bool stacked = Stack is not null;
        lock (_activeGate)
            _active.Remove(this);
        ToastStack.Detach(this); // deck path: survivors reflow (and promote) via the group
        owner?.Remove(this); // disposes this toast + its card
        if (!stacked && owner is not null)
            PositionToasts(owner); // reflow the survivors up
    }

    // ── IVisualEffect — node opacity fades; the card slides in from its anchored horizontal edge.
    // Deck members compose a SECOND, independent transform on top: the collapse⇄expand tween's
    // offset/scale (a toast can be mid-enter while its deck is mid-expand). ──

    /// <summary>The deck's depth fade (cards past depth 3 vanish); 1 outside a deck. The enter/leave
    /// fade stays on the node-level Opacity, so the two never fight over one layer.</summary>
    float IVisualEffect.EffectOpacity => _stackOpacity;

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        if (_animProgress < 0.999f)
        {
            // Slide in from the left for left-anchored corners, from the right otherwise.
            float dir = NotificationLayout.IsLeft(_position) ? -1f : 1f;
            ctx.Translate(dir * (1f - Eased) * SlideDistance, 0f);
        }

        if (Stack is null)
            return;

        // Bridge the deck's in-flight visual offset against the settled layout offset. Both are
        // corner-relative distances, so the sign flips with the anchored edge.
        float dy = NotificationLayout.IsBottom(_position) ? _stackOffset - _stackVisualOffset : _stackVisualOffset - _stackOffset;
        if (dy != 0f)
            ctx.Translate(0f, dy);

        if (_stackScale != 1f)
        {
            // Depth shrink about the centre of the card's corner-anchored edge, so that edge holds its
            // line — the world-space pivot recipe from OverlayMotion.Apply / ModalDialog.ApplyCardZoom.
            float px = _card.X + _card.Width / 2f;
            float py = NotificationLayout.IsBottom(_position) ? _card.Y + _card.Height : _card.Y;
            var (wx, wy) = ctx.TransformPoint(px, py);
            ctx.Translate(-wx, -wy);
            ctx.Scale(_stackScale, _stackScale);
            ctx.Translate(wx, wy);
        }
    }

    bool IVisualEffect.ClipToBounds => false;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };

    protected override void OnDisposing()
    {
        StopAnim();
        lock (_activeGate)
            _active.Remove(this);
        ToastStack.Detach(this); // clean unregistration on every disposal path, not just DismissNow
        base.OnDisposing();
    }

    // ── ToastStack integration (Sonner deck; see ToastStack) ──

    /// <summary>Snap this member's layout to its settled slot: <paramref name="offset"/> is the running
    /// distance from the corner, and behind cards go hit-transparent while collapsed so only the front
    /// card's close button is clickable.</summary>
    internal void ApplyStackLayout(int offset, bool hitTransparent)
    {
        _stackOffset = offset;
        _card.IsHitTestTransparent = hitTransparent;
        PerformLayout();
        Invalidate();
    }

    /// <summary>The deck's CURRENT visual for this member — the in-flight offset/scale/opacity the
    /// effect transform bridges against the settled layout offset.</summary>
    internal void SetStackVisual(float offset, float scale, float opacity)
    {
        _stackVisualOffset = offset;
        _stackScale = scale;
        _stackOpacity = opacity;
    }

    internal void ResetStackVisual()
    {
        _card.IsHitTestTransparent = false;
        _stackVisualOffset = _stackOffset;
        _stackScale = 1f;
        _stackOpacity = 1f;
    }

    internal int MeasureCardHeight() => _card.Measure(new Size(_card.Width, int.MaxValue)).Height;

    /// <summary>Release the frame tick while the deck is hovered — a settled toast whose dwell clock is
    /// frozen has nothing to animate. No-op mid-enter/leave; those still need their tween ticks.</summary>
    internal void SuspendDwell()
    {
        if (!_leaving && _animProgress >= 1f)
            StopAnim();
    }

    /// <summary>Re-arm the dwell clock's frame tick after the deck un-hovers.</summary>
    internal void ResumeDwell()
    {
        if (!_leaving && _animProgress >= 1f && _duration > TimeSpan.Zero)
            StartAnim();
    }

    private static Toast[] ActiveSnapshot()
    {
        lock (_activeGate)
            return [.. _active];
    }

    internal static int ActiveCountForTest
    {
        get
        {
            lock (_activeGate)
                return _active.Count;
        }
    }

    internal int StackOffsetForTest => _stackOffset;

    internal (float Offset, float Scale, float Opacity) StackVisualForTest => (_stackVisualOffset, _stackScale, _stackOpacity);

    internal bool LeavingForTest => _leaving;
}
