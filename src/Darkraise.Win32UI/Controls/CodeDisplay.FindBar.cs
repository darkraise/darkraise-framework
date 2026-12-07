namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class CodeDisplay
{
    // ── Find/replace bar (code.md:78-82, motion :132, keyboard :151-153) ──
    //
    // FindReplaceBar is a REAL child control tree, but CodeDisplay is a plain Control (not a
    // ContainerControl), so it is hosted the way DataGrid hosts its cell/header controls
    // (DataGrid.CellHost.cs/DataGrid.HeaderHost.cs): no Control.Parent link, only OwnerWindow — attached,
    // measured, arranged, painted, and hit-tested by hand instead of via Add()/Children. This keeps the
    // bar fully isolated from CodeDisplay's own MeasureOverride/scroll metrics (decision 1) while still
    // giving it a real TextBox (native EDIT child HWND, typing/IME/focus all work) rather than a painted
    // simulation.

    /// <summary>
    /// When false, Ctrl+F/Ctrl+H only raise <see cref="FindRequested"/>/<see cref="ReplaceRequested"/> —
    /// exactly today's behavior, for a host that supplies its own find UI. True by default.
    /// </summary>
    public bool UseBuiltInFindBar { get; set; } = true;

    // The LOGICAL open flag — flips synchronously on Show/Hide, exactly like every other CodeDisplay
    // popup's *Active flag (_completionActive, _signatureActive, ...). Kept separate from
    // _findBarMotion.IsVisible / _findBar.Visible, which linger true through the leave fade so painting
    // (RenderFindBar) continues to show the bar during that fade. Input (TryFindBarMouse*) gates on
    // THIS flag, so the bar is deliberately dead to clicks during the leave fade — only paint lingers.
    private bool _findBarOpen;

    /// <summary>Whether the built-in find/replace bar is currently open (flips immediately on Show/Hide;
    /// does not linger through the close animation — see code.md:132's find-bar slide).</summary>
    public bool IsFindBarVisible => _findBarOpen;

    /// <summary>Show the find bar (find row only) and focus its find field.</summary>
    public void ShowFindBar()
    {
        EnsureFindBar();
        _findBarOpen = true;
        _findBar!.Visible = true;
        OpenPopupMotion(_findBarMotion);
        Invalidate();
        _findBar.FocusFindInput();
    }

    /// <summary>
    /// Show the find bar pre-filled with <paramref name="query"/> and run that search immediately
    /// (with whatever match toggles the bar currently holds), so the bar opens already counting
    /// matches instead of waiting for the user to type.
    /// </summary>
    public void ShowFindBar(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureFindBar();
        _findBar!.SeedQuery(query);
        ShowFindBar();
    }

    /// <summary>Show the find bar with its replace row expanded, and focus the replace field.</summary>
    public void ShowReplaceBar()
    {
        EnsureFindBar();
        _findBarOpen = true;
        _findBar!.IsReplaceExpanded = true;
        _findBar.Visible = true;
        OpenPopupMotion(_findBarMotion);
        Invalidate();
        _findBar.FocusReplaceInput();
    }

    /// <summary>Hide the find bar (plays its exit slide). Does not clear the active search — see <see cref="ClearSearch"/>.</summary>
    public void HideFindBar()
    {
        if (_findBar is null)
            return;
        _findBarOpen = false;
        ClosePopupMotion(_findBarMotion);
        Invalidate();
    }

    // Esc/close-X (decision 5): hide, return focus to the editor text, and clear the search — matches the
    // pre-existing editor-Esc contract (highlights die with the bar).
    private void CloseFindBar()
    {
        HideFindBar();
        Focus();
        ClearSearch();
    }

    private void EnsureFindBar()
    {
        if (_findBar is not null)
            return;
        _findBar = new FindReplaceBar(this) { Visible = false };
        _findBar.CloseRequested += CloseFindBar;
    }

    private void DisposeFindBar()
    {
        if (_findBar is null)
            return;
        _findBar.CloseRequested -= CloseFindBar;
        _findBar.Dispose();
        _findBar = null;
        _findBarPressed = null;
        _findBarHovered = null;
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged(); // base FIRST — stamps the theme generation before any dependent refresh
        // The bar is a persistent visual-node subtree with no Parent link back into the window's tree,
        // so the host window's RefreshThemeTree walk can never reach it through Children — it never
        // subscribes to TokensChanged either (only HWND-owning controls do, in CreateHandleCore).
        // Without this propagation its cached chrome (SurfaceOverlay/Border — constant in
        // ComputeBoxStyle, so no interaction ever recomputes it) stays stale forever after a runtime
        // theme switch. Mirrors how DataGrid-hosted controls resync via the OwnerWindow attach seam —
        // but this bar attaches once and lives on, so it needs the live-switch path too.
        if (_findBar is not null)
            ContainerControl.RefreshThemeTree(_findBar);
    }

    // Idempotent re-attempt (mirrors DataGrid.CellHost's GetOrCreateCellControl): a bar built before
    // CodeDisplay has a live window still attaches once one exists.
    private void AttachFindBar()
    {
        if (_findBar is null)
            return;
        _findBar.IsVisualNode = true;
        if (_findBar.OwnerWindow is null)
        {
            _findBar.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
            ContainerControl.PropagateVisualMode(_findBar);
        }
    }

    /// <summary>
    /// Recompute the bar's pinned top-right rest rect AND its current (possibly mid-slide) paint/hit-test
    /// rect, then arrange the bar's own children to match. Called from <see cref="UpdateLayout"/> — i.e.
    /// on EVERY real layout pass, not just when the bar opens — so a resize/scroll mid-animation
    /// re-applies the CURRENT slide offset instead of snapping the bar to its rest position (the Carousel
    /// PerformLayout precedent — Carousel.cs:239-265 — for the same "re-apply the in-flight offset on
    /// every arrange" reason). A no-op while the bar has never been shown.
    /// </summary>
    private void ArrangeFindBar(Rectangle content)
    {
        if (_findBar is null)
            return;
        AttachFindBar();

        var size = _findBar.Measure(new Size(int.MaxValue, int.MaxValue));
        int restX = content.X + content.Width - size.Width - Tokens.SpacingSm;
        int restY = content.Y + Tokens.SpacingSm;
        _findBarRestRect = new Rectangle(restX, restY, size.Width, size.Height);

        _findBar.Width = size.Width;
        _findBar.Height = size.Height;
        _findBar.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        bool entering = _findBarMotion.State != PopupMotion.MotionState.Leaving;
        float e = OverlayMotion.Ease(_findBarMotion.Progress, entering);
        int slide = size.Height + Tokens.SpacingSm; // fully off the top edge at progress 0
        int curY = restY - (int)((1f - e) * slide);
        _findBarRect = new Rectangle(restX, curY, size.Width, size.Height);
    }

    private void RenderFindBar(IDrawingContext ctx)
    {
        if (_findBar is null || _findBarRect.Width <= 0 || _findBarRect.Height <= 0)
            return;
        var state = ctx.SaveState();
        ctx.Translate(_findBarRect.X, _findBarRect.Y);
        VisualTreeRenderer.Render(_findBar, ctx, _findBarRect.Width, _findBarRect.Height);
        ctx.RestoreState(state);
    }

    // ── Mouse dispatch (DataGrid.CellHost-style manual forwarding — see class remarks) ──

    private Control? _findBarPressed;
    private Control? _findBarHovered;

    private bool TryFindBarMouseDown(int x, int y)
    {
        if (_findBar is null || !_findBarOpen)
            return false;
        var r = _findBarRect;
        if (x < r.X || x >= r.X + r.Width || y < r.Y || y >= r.Y + r.Height)
            return false;

        var target = HitTestEngine.HitTest(_findBar, x - r.X, y - r.Y) ?? _findBar;

        // Route focus to the hit field/button: the bar is not in the window's control tree, so
        // InputRouter's own click focus lands on this editor — without this redirect, typing
        // after a click in the find field goes into the document (the Popover.FocusChild
        // precedent for manually-hosted subtrees).
        for (var c = target; c is not null && !ReferenceEquals(c, _findBar); c = c.Parent)
        {
            if (c.Focusable)
            {
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(c);
                break;
            }
        }

        var (tlx, tly) = FindBarLocalPoint(target, x, y);
        _findBarPressed = target;
        target.IsPressed = true;
        target.OnMouseDown(MouseButton.Left, tlx, tly);
        BeginMouseCapture();
        Invalidate();
        return true;
    }

    private bool TryFindBarMouseMove(int x, int y)
    {
        if (_findBar is null)
            return false;

        if (_findBarPressed is not null)
        {
            var (tlx, tly) = FindBarLocalPoint(_findBarPressed, x, y);
            _findBarPressed.OnMouseMove(tlx, tly);
            return true;
        }

        if (!_findBarOpen)
            return false;

        var r = _findBarRect;
        bool inside = x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
        Control? hit = inside ? HitTestEngine.HitTest(_findBar, x - r.X, y - r.Y) ?? _findBar : null;

        if (!ReferenceEquals(hit, _findBarHovered))
        {
            if (_findBarHovered is not null)
            {
                _findBarHovered.IsHovered = false;
                _findBarHovered.OnMouseLeave();
            }
            _findBarHovered = hit;
            if (hit is not null)
            {
                hit.IsHovered = true;
                hit.OnMouseEnter();
            }
            Invalidate();
        }

        if (hit is not null)
        {
            var (tlx, tly) = FindBarLocalPoint(hit, x, y);
            hit.OnMouseMove(tlx, tly);
        }
        return inside;
    }

    private bool TryFindBarMouseUp(int x, int y)
    {
        if (_findBarPressed is null)
            return false;
        var r = _findBarRect;
        var (tlx, tly) = FindBarLocalPoint(_findBarPressed, x, y);
        bool stillOver = x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

        var pressed = _findBarPressed;
        pressed.IsPressed = false;
        pressed.OnMouseUp(MouseButton.Left, tlx, tly);
        if (stillOver)
            pressed.OnClick();

        _findBarPressed = null;
        EndMouseCapture();
        Invalidate();
        return true;
    }

    /// <summary>Point local to <paramref name="target"/> (within the bar's subtree) for a point at bar-local (x, y).</summary>
    private (int X, int Y) FindBarLocalPoint(Control target, int x, int y)
    {
        var r = _findBarRect;
        int lx = x - r.X;
        int ly = y - r.Y;
        for (Control? c = target; c is not null && c != _findBar; c = c.Parent)
        {
            lx -= c.X;
            ly -= c.Y;
        }
        return (lx, ly);
    }

    // ── Test seams (HWND-free; see CodeDisplayFindReplaceBarTests) ──

    internal FindReplaceBar? FindBarForTest => _findBar;
    internal Rectangle FindBarRectForTest => _findBarRect;
    internal Rectangle FindBarRestRectForTest => _findBarRestRect;
    internal bool FindBarMotionAnimatingForTest => _findBarMotion.IsAnimating;

    // The sliding bar starts a full bar height above the content box, and the popups size themselves
    // from their content, not from this control's height; both paint unclipped in the foreground pass,
    // so they reach past this control's dirty extent. A popup the last paint drew needs one more whole
    // repaint to be erased once it has gone.
    protected override bool InvalidatesWholeWindow => _findBarMotion.IsAnimating || AnyPopupShown() || _popupPaintedLastFrame;

    /// <summary>Advance the shared popup/find-bar motion clock — mirrors Carousel.TickForTests.</summary>
    internal void TickFrameForTest(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);

    /// <summary>Drive the REAL mouse dispatch path (CodeDisplay.OnMouseDown), same intent as DataGrid.RouteLeftClickForTest.</summary>
    internal void RouteMouseDownForTest(int x, int y) => OnMouseDown(MouseButton.Left, x, y);

    internal void RouteMouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal void RouteMouseUpForTest(int x, int y) => OnMouseUp(MouseButton.Left, x, y);
}
