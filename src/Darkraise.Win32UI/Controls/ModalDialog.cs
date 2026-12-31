namespace Darkraise.Win32UI.Controls;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Modal overlay with a centered card laid out as three parts — Header (title +
/// close button), Body (<see cref="Content"/>), and Footer (<see cref="Footer"/>).
/// Mirrors the web template's <c>&lt;Dialog&gt;</c>: a topmost visual-node child of
/// the Window covering the client area with a blurred, dimmed backdrop. Dismissible
/// via Escape, the close button, or clicking outside the card when
/// <see cref="Dismissible"/> is true. <see cref="Variant"/> tints only the leading
/// <see cref="TitleIcon"/> — the border and title text stay neutral.
/// </summary>
/// <remarks>
/// Usage:
/// <code>
/// var dialog = new ModalDialog { Title = "Confirm", Variant = SemanticVariant.Accent };
/// dialog.Content = View.Label("Delete this item?");
/// dialog.Footer = footerButtons;
/// window.Add(dialog);
/// dialog.IsOpen = true;
/// </code>
/// </remarks>
public class ModalDialog : ContainerControl, IFrameTickable, IVisualEffect, IOverlayHost
{
    // A topmost child of whatever hosts it: nothing painted by a sibling subtree may composite over
    // it, so while this control is visible the renderer stops hoisting overlay decorations out of
    // any scope containing it, at any depth. Closed, it is invisible and imposes no such barrier.
    internal override bool IsTopmostOverlay => true;

    /// <summary>Children are arranged on the dialog card, which paints <c>SurfaceRaised</c>.</summary>
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Raised;

    private const int Pad = 20;
    private const int HeaderH = 56;
    private const int FooterH = 60;

    /// <summary>modals.md: 80px is the button-width FLOOR so "Cancel" and "Retry" match — never a
    /// fixed size, or a verb label like "Save changes" would clip.</summary>
    private const int PresetButtonMinWidth = 80;
    private const int CloseHit = 28;
    private const int CloseGlyph = 13;
    private static int TitleIconGap => Tokens.SpacingSm;

    // Vertical breathing room around the body content — applied equally above and
    // below so the content sits centered between the header and footer dividers.
    private const int BodyPad = 16;

    // Right inset for the body, smaller than Pad so a scrollable body's scrollbar sits
    // near the card edge instead of being pushed in by the full content padding.
    private const int BodyPadR = 6;

    // Card sizes to its content, clamped to these bounds (and to the window minus
    // a margin). Long content should host a ScrollViewer, which fills the capped
    // body height and scrolls. A ScrollViewer with HugContent set instead takes
    // its content's height up to the cap, for a body that is usually short.
    private const int MinCardW = 280;
    private const int MaxCardW = 560;
    private int _outerMargin = 40;

    /// <summary>Upper bound for the CONTENT-SIZED height, in px. Null (default) lets the card grow to
    /// the window minus <see cref="OuterMargin"/>. A hard 600 used to live here, which meant the only
    /// way to a taller dialog was an authored <see cref="CardHeight"/> — and a caller reaching for one
    /// had to reproduce this class's private chrome constants to compute it.</summary>
    public int? MaxAutoHeight { get; set; }

    public int OuterMargin
    {
        get => _outerMargin;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (_outerMargin == value)
                return;
            _outerMargin = value;
            PerformLayout();
            Invalidate();
        }
    }

    public ModalDialog()
    {
        UsesBoxModel = true;
        Visible = false;
        Focusable = true;
        // MS-30: the × is a REAL control (tabbable, Enter/Space, §6 ring via the central pass) —
        // the close dismisses regardless of Dismissible (it's an explicit affordance) — but not
        // while busy, when ALL dismissal is suspended (modals.md Busy row).
        _closeButton = new OverlayCloseButton(() => RequestClose(DialogResult.Cancel)) { GlyphSize = CloseGlyph };
        Add(_closeButton);
    }

    private readonly OverlayCloseButton _closeButton;
    internal OverlayCloseButton CloseButtonForTest => _closeButton;

    public string Title { get; set; } = "";

    /// <summary>Optional icon shown to the left of the title, tinted with the variant accent.</summary>
    public IconKind? TitleIcon { get; set; }

    /// <summary>Painter used in place of <see cref="TitleIcon"/> when set, into the same slot and with
    /// the same accent. A caller whose icon is a delegate rather than an <see cref="IconKind"/> — a
    /// themed icon set, a sprite from a game's own art — has no other way into the header.</summary>
    public CustomIconPainter? TitlePainter { get; set; }

    private int _titleIconSize = 18;

    /// <summary>Side of the square slot <see cref="TitleIcon"/> or <see cref="TitlePainter"/> draws into.
    /// Clamped to 8..40 so the slot stays inside the 56px header band with room above and below. The slot
    /// counts toward the card's measured width, so a change relays the dialog out, not just repaints it.</summary>
    public int TitleIconSize
    {
        get => _titleIconSize;
        set
        {
            int clamped = System.Math.Clamp(value, 8, HeaderH - 16);
            if (clamped == _titleIconSize)
                return;
            _titleIconSize = clamped;
            PerformLayout();
            Invalidate();
        }
    }

    /// <summary>A second, quieter run after the title: the subject's own name, so a header can say
    /// what it is editing without the title having to spell out a verb.</summary>
    public string? Subtitle { get; set; }

    public bool Dismissible { get; set; } = true;

    /// <summary>Asked on a scrim click of a <see cref="Dismissible"/> dialog; false keeps it open. A form
    /// returns false while it holds unsaved edits (modals.md Do/Don't). Esc and the close × do not ask:
    /// they are deliberate.</summary>
    public Func<bool>? ScrimCloses { get; set; }

    /// <summary>Show the close (×) button in the top-right of the header.</summary>
    public bool ShowCloseButton
    {
        get => _showCloseButton;
        set
        {
            if (_showCloseButton == value)
                return;
            _showCloseButton = value;
            // The × is a real child whose Visible flag syncs during layout (MS-30), and the
            // title's right edge moves with it.
            PerformLayout();
            Invalidate();
        }
    }
    private bool _showCloseButton = true;

    /// <summary>Semantic colour applied to the leading <see cref="TitleIcon"/> only — the card
    /// border and title text stay neutral (modals.md).</summary>
    public SemanticVariant Variant { get; set; } = SemanticVariant.Default;

    /// <summary>Backdrop blur radius in DIPs applied behind the card. Set 0 to disable (flat scrim only).</summary>
    public float BackdropBlur { get; set; } = 8f;

    /// <summary>
    /// Fixed card width in DIPs, overriding the default content-sized [<see cref="MinCardW"/>,
    /// <see cref="MaxCardW"/>] clamp. Null (default) preserves the existing auto-sizing behavior
    /// exactly. Still capped to the owner bounds minus <see cref="OuterMargin"/> — a card wider than its
    /// own window is a bug, not a feature — so a large value degrades gracefully in most owners,
    /// floored at <see cref="MinCardW"/> below a <see cref="OuterMargin"/>*2 + <see cref="MinCardW"/>-wide
    /// owner. <see cref="AlertDialog"/> sets 360 (modals.md's fixed Small size), comfortably under
    /// that cap in any realistic window.
    /// </summary>
    public int? CardWidth { get; set; }

    /// <summary>
    /// Fixed card height in DIPs, overriding the default content-sized clamp against
    /// <see cref="MaxAutoHeight"/>. Null (default) preserves the existing auto-sizing behavior exactly.
    /// Capped to the owner bounds minus <see cref="OuterMargin"/>, mirroring <see cref="CardWidth"/>'s
    /// window clamp above — floored at header height + <see cref="Pad"/>, or header height +
    /// <see cref="FooterH"/> when <see cref="Footer"/> is set (the card can never be shorter than
    /// its own header plus footer).
    /// </summary>
    public int? CardHeight { get; set; }

    /// <summary>
    /// The space between the card and its body, per side. Null (the default) keeps the standard inset:
    /// <see cref="Pad"/> on the left, 6px on the right so a scrollbar sits near the edge, and 16px above
    /// and below. A value is measured from inside the card's border and between the header and footer
    /// hairlines, so <see cref="Padding.Zero"/> seats a body that brings its own padding flush against all
    /// four without covering any of them. With no footer, a flush body reaches into the card's rounded
    /// bottom corners; without a header row (<see cref="ShowHeaderRow"/> false), it likewise reaches the
    /// top corners.
    /// </summary>
    public Padding? BodyInset { get; set; }

    // What the card spends on the body beyond the content's own size, per axis. An explicit inset adds
    // the 1px border on each side, the header hairline (or the top border without a header row) and,
    // with no footer, the bottom border; the footer's hairline is the footer's own first row.
    private int BodyChromeWidth => BodyInset is { } inset ? inset.Horizontal + 2 : Pad + BodyPadR;

    private int BodyChromeHeight => BodyInset is { } inset ? inset.Vertical + (Footer is null ? 2 : 1) : BodyPad * 2;

    private Rectangle BodyRect(Rectangle card)
    {
        if (BodyInset is not { } inset)
        {
            // Equal BodyPad above (below the header divider) and below (above the
            // footer divider / card bottom) so the content is vertically balanced.
            int bodyTop = card.Y + HeaderHeight + BodyPad;
            int bodyBottom = card.Bottom - (Footer is not null ? FooterH : 0) - BodyPad;
            return new Rectangle(card.X + Pad, bodyTop, card.Width - Pad - BodyPadR, System.Math.Max(bodyBottom - bodyTop, 0));
        }

        int top = card.Y + HeaderHeight + 1 + inset.Top;
        int bottom = card.Bottom - (Footer is not null ? FooterH : 1) - inset.Bottom;
        return new Rectangle(
            card.X + 1 + inset.Left,
            top,
            System.Math.Max(card.Width - BodyChromeWidth, 0),
            System.Math.Max(bottom - top, 0)
        );
    }

    /// <summary>
    /// Whether the Header row (title/icon/close-button + its divider hairline) is reserved and
    /// painted at all. True for every ordinary <see cref="ModalDialog"/>. <see cref="AlertDialog"/>
    /// overrides this to <c>false</c> — modals.md's AlertDialog anatomy has no Header bullet; its
    /// title renders inside the body, directly under the icon badge.
    /// </summary>
    protected virtual bool ShowHeaderRow => true;

    /// <summary>Reserved header height for layout purposes — 0 when <see cref="ShowHeaderRow"/> is false.</summary>
    private int HeaderHeight => ShowHeaderRow ? HeaderH : 0;

    /// <summary>
    /// The control <see cref="Core.InputRouter.PushFocusScope"/> focuses when this dialog opens —
    /// modals.md: the first focusable control in the body, else the default footer button. Null
    /// leaves focus on the dialog itself. <see cref="AlertDialog"/> overrides this to return its
    /// Cancel button (or the type-to-confirm input).
    /// </summary>
    protected virtual Control? GetInitialFocus()
    {
        if (Content is { } body)
        {
            // A long body hosts a ScrollViewer, whose viewport is a tab stop ahead of its own content once it
            // overflows; opening on it would ring the whole body instead of reaching the first field.
            var focusable = Core.FocusManager.GetFocusableControls(body);
            if ((focusable.Find(control => control is not ScrollViewer) ?? focusable.FirstOrDefault()) is { } first)
                return first;
        }
        return DefaultButton is { Enabled: true, Visible: true } defaultButton ? defaultButton : null;
    }

    /// <summary>
    /// Whether Esc closes this dialog. Default gates on <see cref="Dismissible"/> and suspends
    /// while <see cref="IsBusy"/> — modals.md Busy row: "Esc/scrim dismissal suspended".
    /// <see cref="AlertDialog"/> overrides this to cancel regardless of <see cref="Dismissible"/>
    /// (which it keeps false, to block scrim-click dismissal) except while busy.
    /// </summary>
    protected virtual bool CanEscapeClose() => Dismissible && !IsBusy;

    internal bool CanCloseAsEscape => IsOpen && CanEscapeClose();

    /// <summary>What Escape does: asks to close with <see cref="DialogResult.Cancel"/> when Escape may close it.</summary>
    internal void CloseAsEscape()
    {
        if (CanCloseAsEscape)
            RequestClose(DialogResult.Cancel);
    }

    internal override Automation.Providers.ControlElementProvider CreateAutomationProvider() =>
        new Automation.Providers.ModalDialogElementProvider(this);

    private bool _isBusy;

    /// <summary>
    /// modals.md ModalDialog Busy row: while a confirm/submit is in flight every dismissal path is
    /// suspended — Esc, scrim click, and the close × — and focus is preserved. The footer primary
    /// button's spinner is consumer-owned: set <see cref="Button.IsBusy"/> on it alongside this
    /// flag (<see cref="AlertDialog"/> wires exactly that for its verb button).
    /// </summary>
    public virtual bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            Invalidate();
        }
    }

    private float? _openDurationMsOverride;
    private float? _closeDurationMsOverride;

    /// <summary>
    /// Enter animation duration. Defaults live to the §7 dialog tempo (<c>ThemeTokens.MotionExpressiveMs</c>)
    /// until a consumer sets it explicitly, which then wins.
    /// </summary>
    public System.TimeSpan OpenDuration
    {
        get => System.TimeSpan.FromMilliseconds(_openDurationMsOverride ?? ThemeTokens.MotionExpressiveMs);
        set => _openDurationMsOverride = (float)value.TotalMilliseconds;
    }

    /// <summary>
    /// Exit animation duration — the §7 60% rule against <see cref="OpenDuration"/> by default, until a
    /// consumer sets it explicitly.
    /// </summary>
    public System.TimeSpan CloseDuration
    {
        get =>
            System.TimeSpan.FromMilliseconds(
                _closeDurationMsOverride ?? ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor
            );
        set => _closeDurationMsOverride = (float)value.TotalMilliseconds;
    }

    internal void ResetOpenDurationForTest() => _openDurationMsOverride = null;

    internal void ResetCloseDurationForTest() => _closeDurationMsOverride = null;

    // ── Enter/leave animation (backdrop fade + card scale + fade) ──
    private float _animProgress; // 0 = hidden, 1 = fully shown
    private float _animTarget = 1f;
    private bool _animRegistered;
    private float Eased => OverlayMotion.Ease(_animProgress, _animTarget > 0f);

    private bool _isOpen;

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            if (value)
            {
                Result = DialogResult.None; // a reopened dialog must not report the last showing's result
                BuildPresetFooterIfNeeded(); // before PushFocusScope below — see the method's note
                Visible = true;
                // Re-attach to the end of parent's children so we paint on
                // top and HitTestEngine (which walks reverse z-order) routes
                // input to us before anything underneath. Use Detach, NOT Remove:
                // Remove disposes the whole subtree (nulling every descendant's Parent,
                // which breaks wheel-routing walk-up); Detach just unlinks for re-parenting.
                if (Parent is ContainerControl cc)
                {
                    cc.Detach(this);
                    cc.Add(this);
                }
                IsHitTestTransparent = false;
                // Traps Tab/Shift+Tab inside this subtree, captures the pre-open focus to
                // restore on close, and moves focus onto the modal (or its first focusable
                // child) so Escape, arrow keys, Enter route to OnKeyDown on the modal subtree,
                // not whatever control was previously focused.
                // Held, not re-resolved later: ContainerControl.DisposeTree nulls OwnerWindow
                // BEFORE Dispose runs (:287-290), so OnDisposing cannot reach the router the
                // ordinary way and a dialog disposed while open would leak its scope forever.
                _scopeRouter = OwnerWindow?.InputRouter;
                _scopeRouter?.PushFocusScope(this, GetInitialFocus());
                _animTarget = 1f;
                if (OwnerWindow?.FrameScheduler is not null)
                {
                    Opacity = Eased; // ramp from current progress (0 on a fresh open)
                    StartAnim();
                }
                else
                {
                    _animProgress = 1f;
                    Opacity = 1f;
                }
                Opened?.Invoke();
            }
            else
            {
                IsHitTestTransparent = true;
                _animTarget = 0f;
                if (Visible && OwnerWindow?.FrameScheduler is not null)
                {
                    // Animate the card + backdrop out; hide + fire Closed on completion.
                    StartAnim();
                }
                else
                {
                    _animProgress = 0f;
                    Opacity = 0f;
                    Visible = false;
                    PopScope();
                    Closed?.Invoke();
                }
            }
            Invalidate();
        }
    }

    // ── Animation driver (main-window FrameScheduler) ──

    private void StartAnim()
    {
        if (OwnerWindow?.FrameScheduler is { } fs && !_animRegistered)
        {
            fs.RegisterContinuous(this);
            _animRegistered = true;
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

    // _isOpen gates the whole test: both fields rest at progress 0 / target 1 from construction,
    // so without it a dialog that has never been opened would claim to be mid-enter.
    bool IOverlayHost.IsEnterInProgress => _isOpen && _animTarget > 0f && _animProgress < 1f;

    internal void SetAnimProgressForTests(float progress) => _animProgress = progress;

    internal void SetAnimTargetForTests(float target) => _animTarget = target;

    internal static Color CardBorderColorForTests => CardBorderColor;

    internal static Color TitleTextColorForTests => TitleTextColor;

    internal Color TitleIconColorForTests => AccentColor;

    internal Rectangle CardRectForTests(Rectangle bounds) => CardRect(bounds);

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        var duration = _animTarget > 0f ? OpenDuration : CloseDuration;
        float step = deltaMs / System.MathF.Max((float)duration.TotalMilliseconds, 1f);
        if (_animProgress < _animTarget)
            _animProgress = System.Math.Min(_animTarget, _animProgress + step);
        else if (_animProgress > _animTarget)
            _animProgress = System.Math.Max(_animTarget, _animProgress - step);

        // Fade the WHOLE dialog (backdrop + card + content) as one node-level
        // opacity layer so it reads as a single unit, not per-control.
        Opacity = Eased;

        if (_animProgress == _animTarget)
        {
            StopAnim();
            if (_animTarget <= 0f)
            {
                Visible = false;
                PopScope();
                Closed?.Invoke();
            }
        }
    }

    // ── IVisualEffect — scales the Content + Footer children about the card centre,
    // in step with the card chrome in OnPaintContent. The fade is the node-level
    // Opacity (above), so EffectOpacity stays 1 to avoid a second, disjoint layer. ──
    float IVisualEffect.EffectOpacity => 1f;

    void IVisualEffect.ApplyEffectTransform(IDrawingContext ctx, float w, float h)
    {
        if (_animProgress >= 0.999f)
            return;
        var card = CardRect(new Rectangle(0, 0, (int)w, (int)h));
        ApplyCardZoom(ctx, card);
    }

    bool IVisualEffect.ClipToBounds => false;

    // Web "zoom-in-95": scale the card 0.95 → 1 about its centre (world-space pivot).
    private void ApplyCardZoom(IDrawingContext ctx, Rectangle card)
    {
        float scale = 0.95f + 0.05f * Eased;
        if (scale >= 1f)
            return;
        float pcx = card.X + card.Width / 2f;
        float pcy = card.Y + card.Height / 2f;
        var (wx, wy) = ctx.TransformPoint(pcx, pcy);
        ctx.Translate(-wx, -wy);
        ctx.Scale(scale, scale);
        ctx.Translate(wx, wy);
    }

    private Core.InputRouter? _scopeRouter;

    /// <summary>Pop this dialog's focus scope if it still holds one. Idempotent.</summary>
    private void PopScope()
    {
        _scopeRouter?.PopFocusScope(this);
        _scopeRouter = null;
    }

    protected override void OnDisposing()
    {
        StopAnim();
        // A dialog disposed while open never runs the close path that pops its scope, and the
        // router then routes every key into a control that no longer exists. Null after any
        // ordinary close, so this fires only on the leak path.
        PopScope();
        base.OnDisposing();
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            // Clear the field before Remove: Remove triggers PerformLayout, which must
            // not measure/arrange the outgoing (disposed) control as the current body.
            if (_content is { } oldContent)
            {
                _content = null;
                Remove(oldContent);
            }
            _content = value;
            if (value is not null)
                Add(value);
        }
    }

    private Control? _footer;
    public Control? Footer
    {
        get => _footer;
        set
        {
            if (_footer is { } oldFooter)
            {
                _footer = null;
                Remove(oldFooter);
            }
            _footer = value;
            if (value is not null)
                Add(value);
        }
    }

    /// <summary>What the last close completed with. Reset to <see cref="DialogResult.None"/> every time
    /// this dialog opens, so a reopened instance never reports the previous showing's result.
    /// <para>Settable by subclasses: <see cref="AlertDialog"/> records its confirm before deferring to
    /// a busy handler that closes later.</para></summary>
    public DialogResult Result { get; protected set; } = DialogResult.None;

    private bool _closePending;

    /// <summary>Raised before a close this dialog was asked to perform. Set
    /// <see cref="WindowClosingEventArgs.Cancel"/> to veto and leave the dialog open. A throwing
    /// handler vetoes too, matching <see cref="Window.Closing"/>: a bug in consumer code must not
    /// become a silent discard of the user's work.</summary>
    public event System.Action<DialogClosingEventArgs>? Closing;

    /// <summary>Footer preset, or null (default) when this dialog supplies its own
    /// <see cref="Footer"/>. Null so <see cref="AlertDialog"/>, which builds its own, never grows a
    /// second row. The row is built lazily when the dialog opens.</summary>
    public DialogButtons? Buttons { get; set; }

    /// <summary>The verb button's label. Required for a preset here: modals.md says these buttons
    /// name the result and are "never 'OK' / 'Yes'".</summary>
    public virtual string? ConfirmText { get; set; }

    /// <summary>The safe-exit button's label. Defaults to "Cancel", which modals.md requires to be
    /// literally that word.</summary>
    public virtual string? CancelText { get; set; }

    /// <summary>
    /// Builds the preset footer row, once, on open. Deferred to open rather than done in a setter so
    /// object-initializer order cannot decide whether the validation below throws, and it must run
    /// BEFORE PushFocusScope: that call walks for the first focusable, and buttons added after it
    /// would be invisible to initial focus with <see cref="DefaultButton"/> still null.
    /// </summary>
    private void BuildPresetFooterIfNeeded()
    {
        if (Buttons is not { } preset || Footer is not null)
            return;
        if (preset is DialogButtons.YesNo or DialogButtons.YesNoCancel)
            throw new System.InvalidOperationException(
                "ModalDialog presets name the result; Yes/No belong to WindowDialog (modals.md)."
            );
        if (string.IsNullOrEmpty(ConfirmText))
            throw new System.InvalidOperationException("A ModalDialog preset requires ConfirmText — it names the result.");

        var confirm = new Button
        {
            Text = ConfirmText!,
            Variant = ButtonVariant.Primary,
            MinWidth = PresetButtonMinWidth,
        };
        confirm.Click += () => RequestClose(DialogResult.OK);
        DefaultButton = confirm;

        if (preset == DialogButtons.OKCancel)
        {
            var cancel = new Button
            {
                Text = CancelText ?? "Cancel",
                Variant = ButtonVariant.Secondary,
                MinWidth = PresetButtonMinWidth,
            };
            cancel.Click += () => RequestClose(DialogResult.Cancel);
            Footer = DialogFooter.Right(cancel, confirm);
        }
        else
        {
            Footer = DialogFooter.Right(confirm);
        }
    }

    /// <summary>The footer's primary button. An Enter that no focused control claims clicks it, and
    /// it carries the busy spinner.</summary>
    public Button? DefaultButton { get; set; }

    /// <summary>Close unconditionally with <paramref name="result"/>, without raising
    /// <see cref="Closing"/>. Use <see cref="RequestClose"/> for a close a handler may refuse.</summary>
    public void Close(DialogResult result)
    {
        Result = result;
        IsOpen = false;
    }

    /// <summary>Ask to close with <paramref name="result"/>: raises <see cref="Closing"/> and closes
    /// only if no handler vetoed. Returns whether the close went ahead.</summary>
    public bool RequestClose(DialogResult result)
    {
        if (!IsOpen || _closePending || IsBusy)
            return false;
        // Set before the veto is raised: handlers run synchronously here, and one that asks again
        // would otherwise recurse through Closing until the stack gives out.
        _closePending = true;
        try
        {
            if (Closing is { } handler)
            {
                var args = new DialogClosingEventArgs(result);
                try
                {
                    handler(args);
                }
                catch (System.Exception)
                {
                    return false;
                }
                if (args.Cancel)
                    return false;
            }
        }
        finally
        {
            _closePending = false;
        }
        Close(result);
        return true;
    }

    public event System.Action? Opened;
    public event System.Action? Closed;

    /// <summary>Variant accent colour — used for the <see cref="TitleIcon"/> stroke only (neutral
    /// border for Default). modals.md: the variant is expressed SOLELY as the leading title icon;
    /// the border and title text stay neutral so a tinted frame never dilutes the
    /// accent-means-interactive rule.</summary>
    protected Color AccentColor => Variant.Colors(Tokens)?.Base ?? Tokens.Border;

    /// <summary>Card outline colour — always the neutral border, regardless of variant (modals.md
    /// Variants: "a tinted border would dilute the accent-means-interactive rule").</summary>
    private static Color CardBorderColor => Tokens.Border;

    /// <summary>Title text colour — always neutral foreground; only <see cref="TitleIcon"/> carries
    /// the variant tint (see <see cref="AccentColor"/>).</summary>
    private static Color TitleTextColor => Tokens.Foreground;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            // No flat fill here — the backdrop (blur of the UI behind + a dimming
            // scrim) is painted in OnPaintContent so it can sample the already-
            // rendered content underneath the dialog.
            ClipChildren = false,
        };

    /// <summary>
    /// Paint the full-window backdrop: a blur of the UI behind the dialog plus a
    /// dimming scrim. Call it first in <c>OnPaintContent</c>, before drawing the card.
    /// </summary>
    protected void PaintBackdrop(IDrawingContext ctx)
    {
        // Painted at full strength; the node-level Opacity (driven by the open
        // progress) fades the whole dialog — backdrop included — as one unit.
        var scrim = ThemeTokens.ScrimModalBackdrop;
        if (BackdropBlur > 0)
            ctx.FillRoundedRectBackdropBlur(0, 0, Width, Height, Graphics.CornerRadius.Zero, BackdropBlur, scrim);
        else
            ctx.FillRectangle(0, 0, Width, Height, scrim);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        PaintBackdrop(ctx);

        // Same rect source as ArrangeOverride/hit-testing/ApplyEffectTransform — the
        // four must agree or chrome, children, and hit targets drift apart.
        var card = CardRect(new Rectangle(0, 0, Width, Height));

        // Scale the card chrome in step with the children (IVisualEffect) about the
        // same card-centre pivot, so the card moves as one rigid unit. The fade is
        // the node-level Opacity — no per-chrome opacity layer here.
        bool animating = _animProgress < 0.999f;
        uint cardState = 0;
        if (animating)
        {
            cardState = ctx.SaveState();
            ApplyCardZoom(ctx, card);
        }

        // Card surface + 1px variant border.
        ctx.FillRoundedRectWithBorder(
            card.X,
            card.Y,
            card.Width,
            card.Height,
            Tokens.RadiusLg,
            Tokens.SurfaceRaised,
            CardBorderColor,
            1f
        );

        // ── Header: optional icon + title (left), close button (right). Suppressed entirely for a
        // subclass (AlertDialog) that renders its own title inside the body. ──
        if (ShowHeaderRow)
        {
            var close = CloseRect(card);
            int titleRight = ShowCloseButton ? close.X - 8 : card.Right - Pad;
            int titleX = card.X + Pad;

            // Icon and text are centred on ONE line box, not on the header band each in their own
            // right. Centred independently they only agree when the font's line box happens to be
            // symmetric about its ink, which it is not: a UI font's ascent runs well past its descent,
            // so the visible text sat a little above a geometrically centred glyph.
            float titleLineH = ThemeRenderer
                .MeasureText(Title.Length > 0 ? Title : "X", Tokens.FontSizeLg, Tokens.FontWeightBold)
                .Height;
            float lineH = System.MathF.Max(titleLineH, TitleIconSize);
            float lineTop = card.Y + ((HeaderH - lineH) / 2f);
            float iconY = lineTop + ((lineH - TitleIconSize) / 2f);
            int textY = (int)System.MathF.Round(lineTop);
            int textH = (int)System.MathF.Ceiling(lineH);
            if (TitlePainter is { } titlePainter)
            {
                titlePainter(ctx, titleX, iconY, TitleIconSize, AccentColor);
                titleX += TitleIconSize + TitleIconGap;
            }
            else if (TitleIcon is { } icon)
            {
                IconPainter.Stroke(ctx, icon, titleX, iconY, TitleIconSize, AccentColor);
                titleX += TitleIconSize + TitleIconGap;
            }
            if (!string.IsNullOrEmpty(Title))
            {
                ctx.DrawText(
                    Title,
                    Tokens.FontFamily,
                    Tokens.FontSizeLg,
                    fontStyle: 1,
                    TitleTextColor,
                    titleX,
                    textY,
                    System.Math.Max(titleRight - titleX, 0),
                    textH,
                    hAlign: 0,
                    vAlign: 1
                );
                titleX +=
                    (int)System.MathF.Ceiling(ThemeRenderer.MeasureText(Title, Tokens.FontSizeLg, Tokens.FontWeightBold).Width)
                    + TitleIconGap;
            }
            if (!string.IsNullOrEmpty(Subtitle))
            {
                ctx.DrawText(
                    Subtitle,
                    Tokens.FontFamily,
                    Tokens.FontSizeLg,
                    fontStyle: 0,
                    Tokens.ForegroundMuted,
                    titleX,
                    textY,
                    System.Math.Max(titleRight - titleX, 0),
                    textH,
                    hAlign: 0,
                    vAlign: 1,
                    trim: true
                );
            }

            // Header / footer hairlines — inset 1px so they sit inside the card border
            // instead of being painted over it. The +0.5 centers the 1px stroke on a
            // single pixel row; on an integer Y it straddles two rows and antialiases
            // into a soft ~2px line.
            ctx.DrawLine(card.X + 1, card.Y + HeaderH + 0.5f, card.Right - 1, card.Y + HeaderH + 0.5f, Tokens.Border, 1f);
        }
        if (Footer is not null)
            ctx.DrawLine(
                card.X + 1,
                card.Bottom - FooterH + 0.5f,
                card.Right - 1,
                card.Bottom - FooterH + 0.5f,
                Tokens.Border,
                1f
            );

        if (animating)
            ctx.RestoreState(cardState);
    }

    // Guards the close-button reorder below: Add() re-enters PerformLayout, and that nested call must be
    // a no-op. The reorder runs before the size check so an unsized dialog never detaches and re-adds
    // its own children while an outer measure is still enumerating them.
    private bool _reorderingCloseButton;

    public override void PerformLayout()
    {
        if (_reorderingCloseButton || _closeButton is null)
            return;

        // Keep the × the LAST child so Tab lands on the content first and the glyph paints above
        // the header chrome. Detach, not Remove — Remove disposes the subtree. This runs before the
        // size check so the list is final before any measure pass: an unsized dialog would otherwise
        // be reordered mid-loop by a nested host layout and break the enumeration in MeasureOverride.
        if (Children.Count > 0 && Children[^1] != _closeButton)
        {
            _reorderingCloseButton = true;
            Detach(_closeButton);
            Add(_closeButton);
            _reorderingCloseButton = false;
        }

        if (Width <= 0 || Height <= 0)
            return;
        var card = CardRect(new Rectangle(0, 0, Width, Height));

        if (Content is not null)
        {
            Content.IsVisualNode = true;
            Content.ArrangeOverride(BodyRect(card));
        }
        if (Footer is not null)
        {
            Footer.IsVisualNode = true;
            Footer.ArrangeOverride(new Rectangle(card.X + Pad, card.Bottom - FooterH + 12, card.Width - Pad * 2, FooterH - 24));
        }

        _closeButton.Visible = ShowHeaderRow && ShowCloseButton;
        _closeButton.IsVisualNode = true;
        var close = CloseRect(card);
        _closeButton.ArrangeOverride(close);

        // A child added outside Content/Footer keeps the base fill behaviour so it
        // is not silently abandoned.
        foreach (var child in Children)
        {
            if (child == _content || child == _footer || child == _closeButton)
                continue;
            ArrangeFill(child, new Rectangle(0, 0, Width, Height));
        }
    }

    // Size the card to its content (header + body + footer), centered, and clamped
    // to [MinCardW, MaxCardW] x [.., MaxAutoHeight] and to the window minus a margin.
    private Rectangle CardRect(Rectangle bounds)
    {
        int headerH = HeaderHeight;
        int footerReserve = Footer is not null ? FooterH : 0;

        // CardWidth/CardHeight (when set) still override the content-sized auto-clamp below, but —
        // per the controller ruling that a card larger than its own window is a bug, not a feature —
        // both are additionally capped to the owner bounds minus Margin. windowMaxW/windowMaxH
        // themselves floor at MinCardW / headerH+Pad respectively, matching the pre-existing
        // null-path floor — but that is a looser, separate bound from the final CardHeight floor
        // below (h = Max(maxH, headerH + footerReserve)), which is headerH+Pad only when there is
        // no Footer; with a Footer set it is headerH+FooterH (116, not 76) — the card can never be
        // shorter than its own header plus footer. Either floor means a sufficiently narrow owner
        // (client width below Margin*2 + MinCardW, or height below Margin*2 + headerH+Pad) can
        // still see the card extend past its edge — the guarantee is "degrades to the floor", not
        // "never overflows any owner".
        int windowMaxW = System.Math.Max(bounds.Width - OuterMargin * 2, MinCardW);
        int maxW = CardWidth is { } cardWidth
            ? System.Math.Min(cardWidth, windowMaxW)
            : System.Math.Clamp(bounds.Width - OuterMargin * 2, MinCardW, MaxCardW);

        int windowMaxH = System.Math.Max(bounds.Height - OuterMargin * 2, headerH + Pad);
        int autoMaxH = MaxAutoHeight is { } autoCap ? System.Math.Min(autoCap, windowMaxH) : windowMaxH;
        int maxH = CardHeight is { } cardHeight ? System.Math.Min(cardHeight, windowMaxH) : autoMaxH;
        int innerMaxW = System.Math.Max(maxW - BodyChromeWidth, 0);
        int maxBodyH = System.Math.Max(maxH - headerH - BodyChromeHeight - footerReserve, 0);

        // Measure the body. A ScrollViewer fills the finite height we offer (and
        // scrolls), unless its HugContent is set, when it returns its content's
        // height up to the offer; natural content (Stack/Label/etc.) returns its own
        // height, so the card ends up exactly as tall as the content up to maxH.
        int contentW = 0,
            contentH = 0;
        if (Content is not null)
        {
            var cs = Content.Measure(new Size(innerMaxW, maxBodyH));
            contentW = cs.Width;
            contentH = cs.Height;
        }

        int footerW = Footer is not null ? Footer.Measure(new Size(innerMaxW, FooterH)).Width : 0;

        float titleTextW =
            !ShowHeaderRow || string.IsNullOrEmpty(Title)
                ? 0f
                : ThemeRenderer.MeasureText(Title, Tokens.FontSizeLg, Tokens.FontWeightBold).Width;
        float subtitleTextW =
            !ShowHeaderRow || string.IsNullOrEmpty(Subtitle)
                ? 0f
                : ThemeRenderer.MeasureText(Subtitle, Tokens.FontSizeLg).Width + TitleIconGap;
        int titleW =
            (ShowHeaderRow && (TitleIcon is not null || TitlePainter is not null) ? TitleIconSize + TitleIconGap : 0)
            + (int)System.MathF.Ceiling(titleTextW + subtitleTextW)
            + (ShowHeaderRow && ShowCloseButton ? CloseHit + 8 : 0);

        int desiredW = BodyInset is null
            ? System.Math.Max(System.Math.Max(contentW, footerW), titleW) + Pad * 2
            : System.Math.Max(contentW + BodyChromeWidth, System.Math.Max(footerW, titleW) + Pad * 2);
        // maxW is already the window-clamped value when CardWidth is set (see above), so using it
        // verbatim here is what actually applies the retro-clamp instead of CardWidth bypassing it.
        int w = CardWidth is not null ? maxW : System.Math.Clamp(desiredW, MinCardW, maxW);

        int bodyH = Content is not null ? BodyChromeHeight + contentH : 0;
        int desiredH = headerH + bodyH + footerReserve;
        // The floor can exceed the cap: headerH + footerReserve is a fixed 116 with a Footer, while
        // maxH shrinks with the window. Math.Clamp THROWS when min > max, so a host shorter than the
        // chrome raised ArgumentException out of every layout pass of an open dialog rather than
        // producing a small card. The floor wins — a card smaller than its own header and footer is
        // not a thing to draw — and the window then clips it, which is what a too-small host means.
        int minH = headerH + footerReserve;
        int h = CardHeight is not null ? System.Math.Max(maxH, minH) : System.Math.Max(System.Math.Min(desiredH, maxH), minH);

        int x = bounds.X + (bounds.Width - w) / 2;
        int y = bounds.Y + (bounds.Height - h) / 2;
        return new Rectangle(x, y, w, h);
    }

    private static Rectangle CloseRect(Rectangle card) =>
        new(card.Right - Pad - CloseHit, card.Y + (HeaderH - CloseHit) / 2, CloseHit, CloseHit);

    private static bool Contains(Rectangle r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    /// <summary>Drives the key path in headless tests, which have no window to route through.</summary>
    internal bool OnKeyDownForTest(int keyCode) => OnKeyDown(keyCode);

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        if (keyCode == 0x1B && CanEscapeClose()) // VK_ESCAPE
        {
            RequestClose(DialogResult.Cancel);
            return true;
        }
        // Button.OnClick guards only its own busy flag, so a disabled or hidden default must be
        // refused here: AlertDialog-style validation disables the button it would otherwise fire.
        if (
            keyCode == 0x0D // VK_RETURN
            && IsOpen
            && !_closePending
            && !IsBusy
            && DefaultButton is { Enabled: true, Visible: true } defaultButton
        )
        {
            defaultButton.OnClick();
            return true;
        }
        return false;
    }

    /// <summary>Drives the scrim-click path in headless tests, which have no pointer.</summary>
    internal void OnMouseDownForTest(int x, int y) => OnMouseDown(MouseButton.Left, x, y);

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        // The close × is a real child control now (MS-30) — its own hit-testing, hover, cursor,
        // and OnClick handle dismissal; only the scrim click stays here. Suspended while busy.
        var card = CardRect(new Rectangle(0, 0, Width, Height));
        if (Dismissible && !IsBusy && !Contains(card, x, y) && (ScrimCloses?.Invoke() ?? true))
            RequestClose(DialogResult.Cancel);
    }
}
