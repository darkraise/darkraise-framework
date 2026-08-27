namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The floating find/replace surface hosted inline inside <see cref="CodeDisplay"/> (code.md:78-82) — a
/// real child control tree (find/replace <see cref="TextBox"/>es, match-toggle buttons, navigation
/// buttons) rather than a painted simulation, so typing/IME/focus all work exactly like any other text
/// field. <see cref="CodeDisplay"/> hosts exactly one instance manually — DataGrid.CellHost-style: no
/// <see cref="Control.Parent"/> link, only <see cref="Control.OwnerWindow"/> — arranging and painting it
/// itself every layout pass (see CodeDisplay.FindBar.cs). Never added to any other control's
/// <see cref="ContainerControl.Children"/>; not public API.
/// </summary>
internal sealed class FindReplaceBar : Panel
{
    // code.md:78-82 — one CellSm row (24px at comfortable density; density-tracked via Tokens, so a
    // runtime density switch resizes the rows — see ApplyTokenSizes/OnThemeChanged); a leading CellSm
    // chevron expands the replace row beneath.
    private int RowH => Tokens.CellSm;
    private const int FieldWidth = 200; // "search input (min 200px)"
    private const int CounterWidth = 64; // fits "99 of 999" / "No results" without truncating

    private readonly CodeDisplay _owner;

    private readonly Button _chevron = new()
    {
        Variant = ButtonVariant.Ghost,
        Icon = IconKind.ChevronRight,
        IconSize = 16f,
    };
    private readonly TextBox _findInput = new()
    {
        Flat = true,
        Placeholder = "Find",
        Width = FieldWidth,
    };
    private readonly Label _counter = new()
    {
        TextColor = ThemeColor.Muted,
        FontSizeKind = FontSize.Small,
        Width = CounterWidth,
    };
    private readonly ToggleIconButton _caseToggle = new() { Icon = IconKind.CaseSensitive };
    private readonly ToggleIconButton _wordToggle = new() { Icon = IconKind.WholeWord };
    private readonly ToggleIconButton _regexToggle = new() { Icon = IconKind.Regex };
    private readonly Button _prevButton = IconNavButton(IconKind.ChevronUp);
    private readonly Button _nextButton = IconNavButton(IconKind.ChevronDown);
    private readonly Button _closeButton = IconNavButton(IconKind.X);

    private readonly TextBox _replaceInput = new()
    {
        Flat = true,
        Placeholder = "Replace",
        Width = FieldWidth,
    };
    private readonly Button _replaceOneButton = new()
    {
        Text = "Replace",
        Variant = ButtonVariant.Outline,
        Size = ButtonSize.Sm,
    };
    private readonly Button _replaceAllButton = new()
    {
        Text = "Replace all",
        Variant = ButtonVariant.Outline,
        Size = ButtonSize.Sm,
    };

    private bool _replaceExpanded;

    private static Button IconNavButton(IconKind icon) =>
        new()
        {
            Variant = ButtonVariant.Ghost,
            Icon = icon,
            IconSize = 16f,
        };

    internal FindReplaceBar(CodeDisplay owner)
    {
        _owner = owner;
        UsesBoxModel = true;

        Add(_chevron);
        Add(_findInput);
        Add(_counter);
        Add(_caseToggle);
        Add(_wordToggle);
        Add(_regexToggle);
        Add(_prevButton);
        Add(_nextButton);
        Add(_closeButton);
        Add(_replaceInput);
        Add(_replaceOneButton);
        Add(_replaceAllButton);

        _replaceInput.Visible = false;
        _replaceOneButton.Visible = false;
        _replaceAllButton.Visible = false;

        View.Tooltip(_caseToggle, "Match case");
        View.Tooltip(_wordToggle, "Whole word");
        View.Tooltip(_regexToggle, "Use regular expression");
        View.Tooltip(_prevButton, "Previous match (Shift+F3)");
        View.Tooltip(_nextButton, "Next match (F3)");
        View.Tooltip(_closeButton, "Close");

        _findInput.TextChanged += OnFindTextChanged;
        _caseToggle.Click += RunSearch;
        _wordToggle.Click += RunSearch;
        _regexToggle.Click += RunSearch;
        _findInput.Submitted += () => SubmitFind((NativeMethods.GetKeyState(0x10) & 0x8000) != 0);
        _findInput.KeyInterceptor = InterceptFindKey;
        _replaceInput.KeyInterceptor = InterceptFindKey;
        _findInput.Cancelled += RaiseCloseRequested;
        _replaceInput.Cancelled += RaiseCloseRequested;

        _prevButton.Click += () => _owner.FindPrevious();
        _nextButton.Click += () => _owner.FindNext();
        _closeButton.Click += RaiseCloseRequested;
        _chevron.Click += () => IsReplaceExpanded = !IsReplaceExpanded;

        _replaceOneButton.Click += () => _owner.Replace(_replaceInput.Text);
        _replaceAllButton.Click += () => _owner.ReplaceAll(_replaceInput.Text);

        _owner.StateChanged += RefreshCounter;
        ApplyTokenSizes();
        RefreshCounter();
    }

    /// <summary>
    /// (Re-)apply the density-tracked <c>Tokens.CellSm</c> row height to every fixed-size child. Called
    /// from the constructor and again from <see cref="OnThemeChanged"/>, because these are EXPLICIT
    /// child sizes the bar owns — a density switch changes <c>CellSm</c> live and nothing else would
    /// ever rewrite them (the children's own theme refresh only rebuilds their box styles).
    /// </summary>
    private void ApplyTokenSizes()
    {
        int rowH = RowH;
        _chevron.Width = rowH;
        _chevron.Height = rowH;
        _findInput.Height = rowH;
        _counter.Height = rowH;
        _prevButton.Width = rowH;
        _prevButton.Height = rowH;
        _nextButton.Width = rowH;
        _nextButton.Height = rowH;
        _closeButton.Width = rowH;
        _closeButton.Height = rowH;
        _replaceInput.Height = rowH;
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged(); // base FIRST — stamps the theme generation before any dependent refresh
        ApplyTokenSizes();
    }

    /// <summary>Raised when the close button is clicked, or Esc is pressed inside either text field.</summary>
    internal event Action? CloseRequested;

    /// <summary>
    /// The field focus was last routed to via <see cref="FocusFindInput"/>/<see cref="FocusReplaceInput"/>.
    /// TextBox.Focus() itself is unobservable without a live window (it relays to the owner window's
    /// InputRouter, a no-op HWND-free), so the real open paths record their focus request here for the
    /// HWND-free acceptance tests. Null until a focus has been requested.
    /// </summary>
    internal TextBox? LastFocusRequestForTest { get; private set; }

    /// <summary>Focus the find field — the Ctrl+F / <c>ShowFindBar()</c> open path routes through this.</summary>
    internal void FocusFindInput()
    {
        LastFocusRequestForTest = _findInput;
        _findInput.Focus();
    }

    /// <summary>Focus the replace field — the Ctrl+H / <c>ShowReplaceBar()</c> open path routes through this.</summary>
    internal void FocusReplaceInput()
    {
        LastFocusRequestForTest = _replaceInput;
        _replaceInput.Focus();
    }

    /// <summary>The find field — <see cref="FocusFindInput"/> targets it.</summary>
    internal TextBox FindInput => _findInput;

    /// <summary>The replace field — <see cref="FocusReplaceInput"/> targets it instead of <see cref="FindInput"/>.</summary>
    internal TextBox ReplaceInput => _replaceInput;

    /// <summary>Whether the replace row (below the find row) is expanded.</summary>
    internal bool IsReplaceExpanded
    {
        get => _replaceExpanded;
        set
        {
            if (_replaceExpanded == value)
                return;
            _replaceExpanded = value;
            _chevron.Icon = value ? IconKind.ChevronDown : IconKind.ChevronRight;
            _replaceInput.Visible = value;
            _replaceOneButton.Visible = value;
            _replaceAllButton.Visible = value;
            // The bar's own footprint changed height — CodeDisplay re-measures it on the next layout
            // pass (UpdateLayout runs before every paint); this only needs to trigger that repaint.
            // Never RequestHostLayout(): this control's Parent is intentionally unset (see class docs),
            // and CodeDisplay's OWN measure/scroll metrics must never react to the bar (decision 1).
            _owner.Invalidate();
        }
    }

    private void RunSearch() => _owner.Find(_findInput.Text, _caseToggle.Checked, _wordToggle.Checked, _regexToggle.Checked);

    private void OnFindTextChanged(string _) => RunSearch();

    /// <summary>
    /// Seed the find field and run its search exactly once. The search must run exactly once — the
    /// first run parks the caret at the end of match 1, and a second Find from there would advance the
    /// counter to match 2. On a materialized native EDIT, setting <c>Text</c> raises EN_CHANGE ->
    /// TextChanged, which would itself run the search; detach the live-search handler across the
    /// assignment so the explicit <see cref="RunSearch"/> below is the sole one on both the live and the
    /// handle-less path.
    /// </summary>
    internal void SeedQuery(string query)
    {
        _findInput.TextChanged -= OnFindTextChanged;
        _findInput.Text = query;
        _findInput.TextChanged += OnFindTextChanged;
        RunSearch();
    }

    /// <summary>Enter (or F3) in either field steps to the next match; Shift+Enter (or Shift+F3) steps back.</summary>
    internal void SubmitFind(bool backward)
    {
        if (backward)
            _owner.FindPrevious();
        else
            _owner.FindNext();
    }

    // TextBox.KeyInterceptor's fixed allowlist (TextBox.cs) includes F3 specifically for this — every
    // other key it's consulted for (Up/Down/Left/Right/Backspace/Delete/PageUp/PageDown) is left alone
    // (returns false) so the native EDIT keeps its normal caret/editing behavior.
    private bool InterceptFindKey(int vk)
    {
        if (vk != VirtualKeys.F3)
            return false;
        SubmitFind((NativeMethods.GetKeyState(0x10) & 0x8000) != 0);
        return true;
    }

    private void RaiseCloseRequested() => CloseRequested?.Invoke();

    // code.md:140-142 — counter "3 of 14", zero matches reads "No results" in ForegroundMuted; the
    // input never turns destructive (HasError is never set true anywhere in this class).
    private void RefreshCounter() =>
        _counter.Text = _owner.MatchCount == 0 ? "No results" : $"{_owner.CurrentMatchIndex + 1} of {_owner.MatchCount}";

    // The bar paints its own SurfaceOverlay chrome (ComputeBoxStyle below), so its children's
    // host-relative state steps must resolve Overlay — its Parent is never set (the bar attaches
    // to the editor by OwnerWindow only), so this is the walk's only source of truth here.
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Overlay;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceOverlay,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            Shadows = Tokens.Raise2,
            ClipChildren = false,
        };

    public override Size MeasureOverride(Size available)
    {
        int w = LayoutRow(
            0,
            0,
            apply: false,
            _chevron,
            _findInput,
            _counter,
            _caseToggle,
            _wordToggle,
            _regexToggle,
            _prevButton,
            _nextButton,
            _closeButton
        );
        int h = Tokens.SpacingSm * 2 + RowH + (_replaceExpanded ? Tokens.SpacingSm + RowH : 0);
        return new Size(w, h);
    }

    public override void PerformLayout()
    {
        if (IsVisualNode ? Width <= 0 || Height <= 0 : Handle == IntPtr.Zero)
            return;

        int row1Y = Tokens.SpacingSm;
        LayoutRow(
            row1Y,
            0,
            apply: true,
            _chevron,
            _findInput,
            _counter,
            _caseToggle,
            _wordToggle,
            _regexToggle,
            _prevButton,
            _nextButton,
            _closeButton
        );

        if (_replaceExpanded)
        {
            int row2Y = row1Y + RowH + Tokens.SpacingSm;
            // Indent past the chevron's own column so the replace field lines up under the find field.
            LayoutRow(row2Y, RowH + Tokens.SpacingXs, apply: true, _replaceInput, _replaceOneButton, _replaceAllButton);
        }
    }

    /// <summary>
    /// Lay out <paramref name="items"/> left-to-right at <paramref name="y"/>, each sized to its own
    /// explicit size (or natural measured size), separated by <c>SpacingXs</c>. Returns the total width
    /// consumed (including the leading/trailing <c>SpacingSm</c> padding) — used for both measurement
    /// (<paramref name="apply"/> false) and the real arrange pass (<paramref name="apply"/> true), so the
    /// two can never disagree.
    /// </summary>
    private int LayoutRow(int y, int leadingIndent, bool apply, params Control[] items)
    {
        int gap = Tokens.SpacingXs;
        int x = Tokens.SpacingSm + leadingIndent;
        foreach (var item in items)
        {
            var measured = item.Measure(new Size(int.MaxValue, RowH));
            int w = item.HasExplicitWidth ? item.Width : measured.Width;
            int h = item.HasExplicitHeight ? item.Height : RowH;
            if (apply)
                item.ArrangeOverride(new Rectangle(x, y, w, h));
            x += w + gap;
        }
        return x - gap + Tokens.SpacingSm;
    }

    protected override void OnDisposing()
    {
        _owner.StateChanged -= RefreshCounter;
        // This control is never added via Add()/Children to any OTHER container, so nothing else ever
        // disposes its children (ContainerControl.Remove/DisposeChildren, which would normally do this,
        // never runs for it — see CodeDisplay.FindBar.cs's DisposeFindBar). Every child here is a leaf
        // (no ContainerControl among them), so one level is enough — this also destroys the find/replace
        // TextBoxes' native EDIT child HWNDs (TextBox.OnDisposing → DestroyEditResources).
        foreach (var child in Children)
            child.Dispose();
        base.OnDisposing();
    }

    // ── Test seams (HWND-free; see CodeDisplayFindReplaceBarTests) ──

    internal ToggleIconButton CaseToggleForTest => _caseToggle;
    internal ToggleIconButton WordToggleForTest => _wordToggle;
    internal ToggleIconButton RegexToggleForTest => _regexToggle;
    internal Button PrevButtonForTest => _prevButton;
    internal Button NextButtonForTest => _nextButton;
    internal Button CloseButtonForTest => _closeButton;
    internal Button ChevronForTest => _chevron;
    internal Button ReplaceOneButtonForTest => _replaceOneButton;
    internal Button ReplaceAllButtonForTest => _replaceAllButton;
    internal Label CounterForTest => _counter;

    /// <summary>
    /// A minimal CellSm-square icon control with a persistent checked state (code.md:80-82: checked =
    /// Primary @14% fill + Primary icon). Deliberately private/non-public — a second consumer promotes
    /// this to a public <c>ToggleIconButton</c> control (spec's Phase-8 ledger note), not before.
    /// </summary>
    internal sealed class ToggleIconButton : Control
    {
        internal ToggleIconButton()
        {
            Cursor = CursorType.Hand;
            Focusable = true;
            UsesBoxModel = true;
        }

        public IconKind Icon { get; set; }

        private bool _checked;

        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value)
                    return;
                _checked = value;
                InvalidateBoxStyle(animate: false);
            }
        }

        protected internal override void OnClick()
        {
            Checked = !Checked;
            base.OnClick(); // fires the inherited Click event
        }

        protected internal override void OnMouseEnter()
        {
            base.OnMouseEnter();
            InvalidateBoxStyle();
        }

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            InvalidateBoxStyle();
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            InvalidateBoxStyle();
        }

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            InvalidateBoxStyle();
        }

        protected override BoxStyle ComputeBoxStyle()
        {
            // code.md:80-82 checked recipe = Primary @14% fill (the SAME SelectionFill token every other
            // "current/selected" item in the editor uses — see CodeDisplay.Rendering.cs's bracket-match fill).
            Color? bg =
                Checked ? Tokens.SelectionFill
                : IsPressed ? Tokens.BorderHover
                : IsHovered ? Tokens.Surface3
                : null;
            return new BoxStyle
            {
                Background = bg,
                Radius = new CornerRadius(Tokens.RadiusSm),
                FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
            };
        }

        public override Size MeasureOverride(Size available) =>
            new(HasExplicitWidth ? AuthoredWidth : Tokens.CellSm, HasExplicitHeight ? AuthoredHeight : Tokens.CellSm);

        protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            var color =
                Checked ? Tokens.Primary.Base
                : IsHovered ? Tokens.Foreground
                : Tokens.ForegroundMuted;
            const float size = 16f;
            float x = contentArea.X + (contentArea.Width - size) / 2f;
            float y = contentArea.Y + (contentArea.Height - size) / 2f;
            IconPainter.Stroke(ctx, Icon, x, y, size, color);
        }

        /// <summary>Test seam: invoke the real click handler (Checked flip + Click event) without a live HWND.</summary>
        internal void ClickForTest() => OnClick();
    }
}
