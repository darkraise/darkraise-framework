namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A single nav row inside a <see cref="Sidebar"/> — icon on the left, label
/// on the right, with hover and active highlighting. Active state paints a
/// uniform 1-pixel primary border around the row and switches the icon and
/// label to the primary accent.
/// </summary>
public class SidebarItem : Panel
{
    [ThemeExempt(
        "hand-tuned rail rhythm: the row's height is pinned to Tokens.ControlHeight in MeasureOverride and "
            + "navigation.md is silent on the inner vertical inset — reconciliation owned by the 8.7 docs pass"
    )]
    private const int RowVerticalPadding = 6;

    private readonly Icon _icon;
    private readonly Label _label;
    private readonly StackLayout _stack;
    private Control? _trailing;
    private Tooltip? _tooltip;
    private Padding _expandedPadding;
    private bool _isActive;
    private bool _isCollapsed;

    // §10: a nav row activates like a button — Enter fires immediately, Space on key-up.
    protected override bool ActivatesOnEnter => true;
    protected override bool ActivatesOnSpace => true;

    public SidebarItem(IconKind icon, string label)
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        Padding = new Padding(Tokens.SpacingMd, RowVerticalPadding);
        _stack = new StackLayout(Orientation.Horizontal, Tokens.SpacingSm) { Align = StackAlign.Center };
        Layout = _stack;

        // Children are hit-test transparent so hover/click target the row, not
        // the inner icon/label — matches the web template's sidebar nav rule
        // where the entire row is the focusable element.
        _icon = new Icon
        {
            Kind = icon,
            IconSize = 16,
            Color = ThemeColor.Muted,
            IsHitTestVisible = false,
        };
        _label = new Label
        {
            Text = label,
            FontSizeKind = FontSize.Sm,
            IsHitTestVisible = false,
        };
        Add(_icon);
        Add(_label);
    }

    internal override ControlElementProvider CreateAutomationProvider() => new SidebarItemElementProvider(this);

    /// <summary>Icon glyph displayed on the left of the row.</summary>
    public IconKind IconKind
    {
        get => _icon.Kind;
        set => _icon.Kind = value;
    }

    /// <summary>Size of the row's icon in pixels. The nav default is 16; a rail that shows icons and
    /// nothing else can afford a larger glyph, which is the only reason this is settable.</summary>
    public float IconSize
    {
        get => _icon.IconSize;
        set
        {
            if (_icon.IconSize == value)
                return;
            _icon.IconSize = value;
            RequestHostLayout();
        }
    }

    /// <summary>Label text displayed next to the icon (hidden when collapsed).</summary>
    public string Label
    {
        get => _label.Text;
        set
        {
            _label.Text = value;
            UpdateTooltip();
        }
    }

    /// <summary>
    /// Optional control hosted at the row's end (a count badge, a kbd hint). Right-docked
    /// past the label and hidden while the sidebar is collapsed. Assigning replaces (and
    /// disposes) the previous trailing control. A non-focusable control is made hit-test
    /// transparent so hover/click keep targeting the row; a focusable one (e.g. a small
    /// button) keeps its own hit-testing.
    /// </summary>
    public Control? Trailing
    {
        get => _trailing;
        set
        {
            if (ReferenceEquals(_trailing, value))
                return;
            if (_trailing is not null)
                Remove(_trailing);
            _trailing = value;
            if (_trailing is not null)
            {
                if (!_trailing.Focusable)
                    _trailing.IsHitTestVisible = false;
                _trailing.Visible = !_isCollapsed;
                Add(_trailing);
            }
            Invalidate();
            RequestHostLayout();
        }
    }

    /// <summary>Whether the row represents the currently-selected page.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
                return;
            _isActive = value;
            _icon.Color = value ? ThemeColor.Primary : ThemeColor.Muted;
            // The label stays Foreground/Default even when active — design-system.md §2 reserves accent
            // for icons/borders, not nav-row text; the border + icon + weight already mark the row current.
            _label.FontWeight = value ? 600 : 400;
            InvalidateBoxStyle();
        }
    }

    /// <summary>
    /// Set by the owning <see cref="Sidebar"/> when the sidebar's collapsed
    /// state changes. Hides the label so only the icon remains visible, shrinks
    /// the row to a <see cref="ThemeTokens.ControlHeight"/> square with the icon
    /// centered (the host centers the square in the rail — mirrors the web
    /// template's <c>mx-auto w-[var(--density-cell)] justify-center</c> rule),
    /// and shows the label as a right-side hover tooltip instead.
    /// </summary>
    internal bool IsCollapsed
    {
        get => _isCollapsed;
        set
        {
            if (_isCollapsed == value)
                return;
            _isCollapsed = value;
            _label.Visible = !value;
            if (_trailing is not null)
                _trailing.Visible = !value;
            if (value)
            {
                _expandedPadding = Padding;
                Padding = Padding.Zero;
            }
            else
            {
                Padding = _expandedPadding;
            }
            _stack.Justify = value ? StackJustify.Center : StackJustify.Start;
            UpdateTooltip();
            PerformLayout();
        }
    }

    /// <summary>The hover tooltip shown in collapsed mode; null until first collapsed.</summary>
    internal Tooltip? LabelTooltip => _tooltip;

    /// <summary>Label opacity during the sidebar's collapse/expand transition.</summary>
    internal void SetLabelFade(float opacity)
    {
        _label.Opacity = opacity;
        if (_trailing is not null)
            _trailing.Opacity = opacity;
    }

    internal float LabelFadeForTests => _label.Opacity;

    private void UpdateTooltip()
    {
        if (_isCollapsed && !string.IsNullOrEmpty(Label))
        {
            // Zero delay mirrors the web template's sidebar TooltipProvider
            // (delayDuration={0}) — icon-only nav needs the label immediately.
            // AnchorToCursor=false: the rail tip must sit at the item's right edge, aligned to the item,
            // not float at the pointer (which moves within the icon square).
            _tooltip ??= new Tooltip
            {
                Placement = PopoverPlacement.Right,
                OpenDelay = TimeSpan.Zero,
                AnchorToCursor = false,
            };
            _tooltip.Text = Label;
            // Re-assigning the same Target runs a full detach/attach cycle,
            // which cancels the hover and closes an open tip — so a Label
            // update while the user is hovering must only touch the text.
            if (!ReferenceEquals(_tooltip.Target, this))
                _tooltip.Target = this;
        }
        else if (_tooltip is not null)
        {
            _tooltip.Target = null;
        }
    }

    // The active border must not move the icon and label.
    private protected override bool InsetsChildrenByBorder => false;

    protected override BoxStyle ComputeBoxStyle()
    {
        // ON-19: the neutral steps resolve from the actual host (§3.1/§6) — the Sidebar's
        // SurfaceSidebar sits on rung 1, so hover = Surface2 and the previously-missing pressed
        // state = Surface3. The old hardcoded Surface1 hover was near-invisible in light mode,
        // where SurfaceSidebar is derived TOWARD Surface1 (SurfaceStyles.DeriveSidebar).
        Color bg;
        if (IsActive && (IsPressed || IsHovered))
        {
            // BoxStyle carries a single Background layer, so the neutral state step and the
            // translucent SelectionFill accent — which the S-1/S-2 sites (Task 3.1/3.2) painted as two
            // sequential fills, hover beneath selection — are pre-composited here into one opaque color
            // instead: straight alpha-over, interpolating RGB toward SelectionFill by SelectionFill's own
            // alpha and then pinning alpha back to opaque. This keeps the evidence assertable (a single
            // deterministic Background value computed from live tokens) without adding a second paint call
            // to a control that renders entirely through the shared box-chrome pipeline.
            var step = IsPressed ? Tokens.PressStepFor(HostSurface) : Tokens.HoverStepFor(HostSurface);
            bg = Color.Lerp(step, Tokens.SelectionFill, Tokens.SelectionFill.A / 255f).WithAlpha(255);
        }
        else if (IsActive)
            bg = Tokens.SelectionFill; // composites over SurfaceSidebar for free via paint order
        else if (IsPressed)
            bg = Tokens.PressStepFor(HostSurface);
        else if (IsHovered)
            bg = Tokens.HoverStepFor(HostSurface);
        else
            bg = Color.Transparent;

        return new BoxStyle
        {
            Background = bg,
            // The accent border rides the box pipeline (inner background fill +
            // separate border ring, like Card) — a hand-stroked outline OVER the
            // full-rect background stacks two AA edges and reads as ~2px.
            BorderColor = IsActive ? Tokens.Primary.Base : (Color?)null,
            BorderWidth = IsActive ? 1f : 0f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
            ClipChildren = true,
        };
    }

    public override Size MeasureOverride(Size available)
    {
        int height = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight;
        int width =
            HasExplicitWidth ? AuthoredWidth
            : _isCollapsed ? height
            : available.Width < int.MaxValue / 2 ? available.Width
            : _stack.Measure(Children, available, Padding).Width;
        return new(width, height);
    }

    public override void PerformLayout()
    {
        base.PerformLayout();
        // The stack flows the trailing control right after the label; re-pin it to the
        // row's end so counts and hints right-align regardless of label width. The
        // stack's Align=Center already resolved the vertical position — keep it.
        if (_trailing is { Visible: true } trailing && Width > 0)
            trailing.ArrangeOverride(
                new Layout.Rectangle(Width - Padding.Right - trailing.Width, trailing.Y, trailing.Width, trailing.Height)
            );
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
}
