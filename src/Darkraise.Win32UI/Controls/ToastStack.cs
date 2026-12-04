namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// How simultaneously visible <see cref="Toast"/>s anchored to the same owner-window corner arrange
/// themselves. Selected app-wide via <see cref="Toast.StackBehavior"/>.
/// </summary>
public enum ToastStackBehavior
{
    /// <summary>Every toast occupies its own slot in a full-height run — the classic expanded layout.</summary>
    Expand,

    /// <summary>
    /// Sonner-style collapsed deck: the newest toast sits in front at the corner and older toasts peek
    /// out behind it, depth-scaled and faded. Hovering the deck expands it to the full run and pauses
    /// every member's auto-dismiss clock until the pointer leaves.
    /// </summary>
    Stack,
}

/// <summary>
/// The per-(owner window, corner) group object behind <see cref="ToastStackBehavior.Stack"/>: owns the
/// collapsed/expanded hover state, computes each member's collapsed and expanded target geometry, and
/// tweens members between them with a scalar that is fully independent of each toast's own enter/leave
/// animation. Members lay out at their CURRENT state's settled rectangle (so hit-testing always matches
/// the settled look) while the in-flight visual difference rides the toast's
/// <c>IVisualEffect.ApplyEffectTransform</c>. Groups are keyed on the owner <see cref="Window"/> AND the
/// corner, so toasts from different windows or corners never cross-stack. Internal by design: it is a
/// transient grouping detail of the imperative Toast API, not a composable control, so it carries no
/// Draml or builder surface.
/// </summary>
internal sealed class ToastStack : Control, IFrameTickable
{
    private static readonly Dictionary<(Window Owner, NotificationPosition Corner), ToastStack> _stacks = [];
    private static readonly Lock _stacksGate = new();

    [ThemeExempt(
        "Sonner deck geometry: the 14px collapsed peek strip mirrors the web reference's lift amount — "
            + "intrinsic design geometry, not themed spacing"
    )]
    private const float CollapsedPeek = 14f;

    [ThemeExempt("Sonner deck geometry: the 0.95-per-depth shrink mirrors the web reference's scale recipe")]
    private const float DepthScale = 0.95f;

    /// <summary>Collapsed cards deeper than this are fully faded out (Sonner shows three).</summary>
    private const int MaxVisibleDepth = 3;

    [ThemeExempt(
        "interaction timing, not a §7 duration (the HoverCard close-grace precedent): the leave grace keeps "
            + "the deck expanded while the pointer crosses the SpacingSm gaps between expanded cards"
    )]
    private const float LeaveGraceMs = 300f;

    private sealed class Member(Toast toast)
    {
        public Toast Toast { get; } = toast;
        public float FromOffset;
        public float ToOffset;
        public float FromScale = 1f;
        public float ToScale = 1f;
        public float FromOpacity = 1f;
        public float ToOpacity = 1f;

        /// <summary>The collapse⇄expand scalar: 1 = settled at the To geometry.</summary>
        public float Progress = 1f;
    }

    private readonly Window _window;
    private readonly NotificationPosition _corner;
    private readonly List<Member> _members = []; // insertion order — newest last (depth 0, the front card)
    private bool _hovered;
    private float _graceRemaining = -1f; // >= 0 → a pointer-leave is pending confirmation
    private bool _tickRegistered;

    private ToastStack(Window window, NotificationPosition corner)
    {
        _window = window;
        _corner = corner;
        // Not part of the visual tree, but FrameScheduler drops tickables without an owner
        // (the Tooltip hover-shim precedent), so wire the owner explicitly.
        OwnerWindow = window;
    }

    /// <summary>Auto-dismiss clocks freeze while the pointer is anywhere over the deck (hover means reading).</summary>
    public bool TimersPaused => _hovered;

    /// <summary>Adds <paramref name="toast"/> to the (owner, corner) group, creating the group on first use.
    /// The new toast becomes the front card; existing members animate one depth deeper.</summary>
    public static ToastStack Adopt(Toast toast, Window owner, NotificationPosition corner)
    {
        ToastStack? stack;
        lock (_stacksGate)
        {
            if (!_stacks.TryGetValue((owner, corner), out stack))
            {
                stack = new ToastStack(owner, corner);
                _stacks[(owner, corner)] = stack;
            }
        }
        toast.Stack = stack;
        stack._members.Add(new Member(toast));
        stack.Retarget(snapNewest: true);
        return stack;
    }

    /// <summary>Removes <paramref name="toast"/> from its group (no-op when it has none), reflowing the
    /// survivors and dropping the group entirely — including its frame-tick registration — when it empties.
    /// Removing a member while the deck is hovered re-opens the leave grace, because a departing card can
    /// no longer report the pointer exit itself.</summary>
    public static void Detach(Toast toast)
    {
        if (toast.Stack is not { } stack)
            return;
        toast.Stack = null;
        toast.ResetStackVisual();
        stack._members.RemoveAll(m => ReferenceEquals(m.Toast, toast));
        if (stack._members.Count == 0)
        {
            stack.StopTick();
            lock (_stacksGate)
                _stacks.Remove((stack._window, stack._corner));
        }
        else
        {
            stack.Retarget();
            // A hovered member's removal fires no leave: its card is disposed, and InputRouter has no
            // removal-notification path, so NotificationCard.HoverChanged can never reach this deck
            // again and _hovered would latch on forever, freezing every survivor's dwell clock.
            // Arming the grace instead makes OnFrameTick re-check true containment.
            // ORDER: this must stay AFTER `toast.Stack = null` and after the member is dropped, so
            // PointerStillInside() refuses to count the departing toast — placed earlier it silently
            // confirms containment against the very toast that is leaving and does nothing at all.
            if (stack._hovered && stack._graceRemaining < 0f)
            {
                stack._graceRemaining = LeaveGraceMs;
                stack.EnsureTick();
            }
        }
    }

    /// <summary>Hover bubbled up from a member's <see cref="NotificationCard"/>. Enter expands the deck
    /// immediately; leave arms a grace window, re-confirmed against true pointer containment on every
    /// expiry, so crossing the gaps between expanded cards, or sliding onto embedded rich content, never
    /// collapses it — and the deck still collapses once the pointer is genuinely outside, even though
    /// neither of those departures produces a card leave of its own.</summary>
    public void OnMemberHoverChanged(bool hovered)
    {
        if (hovered)
        {
            _graceRemaining = -1f;
            SetHovered(true);
        }
        else if (_hovered && _graceRemaining < 0f)
        {
            _graceRemaining = LeaveGraceMs;
            EnsureTick();
        }
    }

    private void SetHovered(bool value)
    {
        if (_hovered == value)
            return;
        _hovered = value;
        Retarget();
        foreach (var m in _members)
        {
            if (value)
                m.Toast.SuspendDwell();
            else
                m.Toast.ResumeDwell();
        }
    }

    private void Retarget(bool snapNewest = false)
    {
        int n = _members.Count;
        if (n == 0)
            return;
        int gap = ThemeManager.Current.SpacingSm;
        var expandedOffsets = new int[n];
        int run = Toast.EdgeInset;
        for (int i = n - 1; i >= 0; i--)
        {
            expandedOffsets[i] = run;
            run += _members[i].Toast.MeasureCardHeight() + gap;
        }

        bool pending = false;
        for (int i = 0; i < n; i++)
        {
            var m = _members[i];
            int depth = n - 1 - i;

            // Hit rectangles snap to the CURRENT state's settled geometry: collapsed members overlap
            // exactly at the corner (reverse-Z hit-testing then finds the front card first), expanded
            // members occupy the full run. Behind cards are additionally hit-transparent while
            // collapsed so a taller card's exposed strip cannot swallow input (front-only close).
            m.Toast.ApplyStackLayout(_hovered ? expandedOffsets[i] : Toast.EdgeInset, hitTransparent: !_hovered && depth > 0);

            float toOffset = _hovered ? expandedOffsets[i] : Toast.EdgeInset + CollapsedPeek * depth;
            float toScale = _hovered ? 1f : MathF.Pow(DepthScale, depth);
            float toOpacity = _hovered || depth < MaxVisibleDepth ? 1f : 0f;

            if (snapNewest && i == n - 1)
            {
                // A newly adopted toast starts settled at its target — its arrival is animated by its
                // own enter slide/fade, not by the stack tween.
                (m.FromOffset, m.FromScale, m.FromOpacity) = (toOffset, toScale, toOpacity);
                (m.ToOffset, m.ToScale, m.ToOpacity) = (toOffset, toScale, toOpacity);
                m.Progress = 1f;
            }
            else if (toOffset != m.ToOffset || toScale != m.ToScale || toOpacity != m.ToOpacity)
            {
                (m.FromOffset, m.FromScale, m.FromOpacity) = CurrentVisual(m);
                (m.ToOffset, m.ToScale, m.ToOpacity) = (toOffset, toScale, toOpacity);
                m.Progress = 0f;
            }

            PushVisual(m);
            pending |= m.Progress < 1f;
        }

        if (pending)
            EnsureTick();
    }

    private static (float Offset, float Scale, float Opacity) CurrentVisual(Member m)
    {
        float e = OverlayMotion.EaseOut(m.Progress);
        return (
            m.FromOffset + (m.ToOffset - m.FromOffset) * e,
            m.FromScale + (m.ToScale - m.FromScale) * e,
            m.FromOpacity + (m.ToOpacity - m.FromOpacity) * e
        );
    }

    private static void PushVisual(Member m)
    {
        var (offset, scale, opacity) = CurrentVisual(m);
        m.Toast.SetStackVisual(offset, scale, opacity);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_graceRemaining >= 0f)
        {
            _graceRemaining -= deltaMs;
            if (_graceRemaining < 0f)
            {
                // Containment can still hold here — the pointer slid onto an embedded rich-content
                // child, which bubbles no hover. Re-arm rather than let the grace lapse: a negative
                // _graceRemaining lets the StopTick below unregister the deck, and only a fresh
                // NotificationCard leave could ever re-arm it, so a pointer that exits from the child
                // without re-crossing a card would latch _hovered on forever. Polling costs a tick —
                // and so a full-window invalidate per frame — for as long as the pointer rests inside
                // the deck. The child does raise its own MouseExited; this deck is simply not wired to
                // it, and subscribing there on expiry would bound the cost to the transition.
                if (PointerStillInside())
                    _graceRemaining = LeaveGraceMs;
                else
                    SetHovered(false);
            }
        }

        float duration = MathF.Max(ThemeTokens.MotionStateMs, 1f); // the feedback.md stack-reflow tempo
        bool pending = false;
        foreach (var m in _members)
        {
            if (m.Progress >= 1f)
                continue;
            m.Progress = MathF.Min(1f, m.Progress + deltaMs / duration);
            PushVisual(m);
            m.Toast.Invalidate();
            pending |= m.Progress < 1f;
        }

        if (!pending && _graceRemaining < 0f)
            StopTick();
    }

    // The leave grace re-checks true containment before collapsing: enter/leave events reach only the
    // deepest hit control, so a pointer that slid from the card onto an embedded rich-content child
    // (which never bubbles hover) must still count as inside the deck.
    private bool PointerStillInside()
    {
        for (var control = _window.HoveredControl; control is not null; control = control.Parent)
        {
            if (control is Toast toast && ReferenceEquals(toast.Stack, this))
                return true;
        }
        return false;
    }

    private void EnsureTick()
    {
        if (_window.FrameScheduler is not { } scheduler)
        {
            // No scheduler (headless / window not shown yet): settle synchronously, mirroring
            // Toast.StartAnim's snap path, so the deck can never wedge mid-tween.
            SettleNow();
            return;
        }
        if (!_tickRegistered)
        {
            scheduler.RegisterContinuous(this);
            _tickRegistered = true;
        }
    }

    private void SettleNow()
    {
        foreach (var m in _members)
        {
            m.Progress = 1f;
            PushVisual(m);
        }
        if (_graceRemaining >= 0f)
        {
            _graceRemaining = -1f;
            if (!PointerStillInside())
                SetHovered(false);
        }
    }

    private void StopTick()
    {
        if (_tickRegistered)
        {
            _window.FrameScheduler?.UnregisterContinuous(this);
            _tickRegistered = false;
        }
    }

    internal static int RegistryCountForTest
    {
        get
        {
            lock (_stacksGate)
                return _stacks.Count;
        }
    }

    internal bool HoveredForTest => _hovered;

    internal int MemberCountForTest => _members.Count;

    internal bool TickRegisteredForTest => _tickRegistered;
}
