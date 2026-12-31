namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public record ThemeTokens
{
    // ── Axis values currently in effect (for diagnostic + introspection use) ──
    public Radius RadiusAxis { get; init; } = Radius.Rounded;
    public BackgroundStyle BackgroundStyle { get; init; } = BackgroundStyle.Solid;

    /// <summary>How a disabled Primary button looks; <see cref="DisabledOpacity"/> does not apply to one that is
    /// <see cref="DisabledPrimaryLook.Neutral"/>.</summary>
    public DisabledPrimaryLook DisabledPrimaryLook { get; init; } = DisabledPrimaryLook.Dimmed;

    // ── Window chrome axis values ──
    /// <summary>Raw window-border intensity level (1–4), for introspection.</summary>
    public int WindowBorderIntensity { get; init; } = 2;

    /// <summary>DWM window-edge border color, blended toward the accent at the active intensity level.</summary>
    public Color WindowBorderColor { get; init; }

    /// <summary>Whether the window caption strip is painted in the accent color.</summary>
    public bool AccentTitleBar { get; init; }

    // Surface colors — numeric elevation scale.
    // Use the role-named tokens (SurfaceBase, SurfaceRaised, etc.) for surface
    // backgrounds. Reserve Surface1/2/3 for component-internal state (hover,
    // press, alternating rows).
    public Color Background { get; init; }
    public Color Surface1 { get; init; }
    public Color Surface2 { get; init; }
    public Color Surface3 { get; init; }

    // Role-named surface tokens.
    // - SurfaceBase: page/window background.
    // - SurfaceRaised: cards, dialogs, raised popup bodies (calendar, date picker, toast).
    // - SurfaceOverlay: floating overlays (combo dropdown, menu popup, multiselect, popover).
    // - SurfaceSunken: recessed wells (tab strips, scroll tracks, search inputs).
    // - SurfaceSidebar: navigation rails.
    // - SurfaceHeader: top/bottom chrome (toolbar, menubar, statusbar).
    public Color SurfaceBase { get; init; }
    public Color SurfaceRaised { get; init; }
    public Color SurfaceOverlay { get; init; }
    public Color SurfaceSunken { get; init; }
    public Color SurfaceSidebar { get; init; }
    public Color SurfaceHeader { get; init; }

    public Color Foreground { get; init; }
    public Color ForegroundMuted { get; init; }
    public Color ForegroundSubtle { get; init; }

    // Structural border for control outlines (inputs, popovers, cards).
    // BorderSubtle is for low-contrast separators (row dividers, chrome
    // separator lines) that should read as "barely there" against the
    // surrounding surface.
    public Color Border { get; init; }
    public Color BorderSubtle { get; init; }
    public Color BorderHover { get; init; }
    public Color BorderFocus { get; init; }

    /// <summary>The outline an input control paints around its own field or box at rest. Equals <see cref="Border"/>
    /// unless it is set; <see cref="ControlBorderContrast.High"/> sets it to a colour at least 3:1 against
    /// <see cref="Background"/>, <see cref="Surface1"/>, <see cref="SurfaceSunken"/>, <see cref="SurfaceRaised"/> and
    /// <see cref="SurfaceOverlay"/>. Lines inside a control, popups and cards stay on <see cref="Border"/>.</summary>
    public Color ControlBorder
    {
        get => _controlBorder ?? Border;
        init => _controlBorder = value;
    }

    /// <summary><see cref="ControlBorder"/> under the pointer. Equals <see cref="BorderHover"/> unless it is set;
    /// <see cref="ControlBorderContrast.High"/> sets it to at least 4:1 against the same surfaces.</summary>
    public Color ControlBorderHover
    {
        get => _controlBorderHover ?? BorderHover;
        init => _controlBorderHover = value;
    }

    private readonly Color? _controlBorder;
    private readonly Color? _controlBorderHover;

    // Semantic color sets
    public ColorSet Primary { get; init; } = null!;
    public ColorSet Destructive { get; init; } = null!;
    public ColorSet Success { get; init; } = null!;
    public ColorSet Warning { get; init; } = null!;

    /// <summary>
    /// Informational accent — typically blue regardless of the active Primary
    /// accent. Mirrors the web template's <c>--info</c> token.
    /// </summary>
    public ColorSet Info { get; init; } = null!;

    /// <summary>
    /// Five chart colors (design-system.md §3.5): slot 0 tracks the live accent
    /// (<c>Primary.Base</c>), slots 1-4 are fixed authored hexes offset off the
    /// semantic hues. Matches the web template's <c>--chart-1..5</c> tokens. Always populated.
    /// </summary>
    public Color[] ChartColors { get; init; } = [];

    /// <summary>
    /// The code.md nine-hue syntax-token palette: eight fixed hexes per theme mode (never altered
    /// by accent or surface-palette presets) plus the live <c>Variable</c> member, which tracks
    /// <see cref="Foreground"/>. <see cref="Darkraise.Win32UI.Controls.CodeHighlighting.SyntaxTheme"/>
    /// is a thin view over this group.
    /// </summary>
    public SyntaxTokens SyntaxTokens { get; init; } = null!;

    // ── Derived state tokens (design-system.md §3.6) ──
    // Every state treatment a control applies is computed once here so no
    // control hand-rolls the alpha/lerp factor.

    /// <summary><c>Primary.Base</c> @ 14% (α = 36), source-over the host surface. Selected / current / open non-solid items.
    /// Under <see cref="SelectionTint.Neutral"/> it is <c>Foreground</c> @ 19% (α = 48) instead, a step above
    /// <see cref="SubtleHoverFill"/>.</summary>
    public Color SelectionFill { get; init; }

    /// <summary>
    /// <c>Primary.Base</c> @ 40% (α = 102), source-over the host surface. The band behind SELECTED
    /// TEXT, in a text box or a code editor — not the same job as <see cref="SelectionFill"/>, which
    /// tints a whole row or item.
    /// <para/>
    /// It has to be far stronger. An item fill covers a large rectangle and only has to read as
    /// "this one is current"; a text selection is a thin band a few pixels tall behind individual
    /// characters, and at 14% over a dark surface it is close to invisible. 40% still leaves the
    /// foreground legible on top, because the text is painted over the band rather than replaced.
    /// </summary>
    public Color TextSelectionFill { get; init; }

    /// <summary><c>Foreground</c> @ 10% (α ≈ 26), paired with <see cref="RadiusSm"/>. Ghost / close-button hover chips.</summary>
    public Color SubtleHoverFill { get; init; }

    /// <summary><c>Foreground</c> @ 19% (α ≈ 48). Hover wash on on-color surfaces (caption strip, active-tab labels).</summary>
    public Color OnColorHoverOverlay { get; init; }

    /// <summary><c>Foreground</c> @ 28% (α ≈ 72) — one step past hover. Pressed wash on on-color surfaces.</summary>
    public Color OnColorPressedOverlay { get; init; }

    /// <summary><c>Primary.Base</c> @ 14% (α = 36). Search-match mark shared by <c>Highlight</c> and the code editor find-matches.</summary>
    public Color HighlightFill { get; init; }

    /// <summary>
    /// Accent-tinted border for the given semantic variant: <c>lerp(Border, variant.Base, 0.5)</c>.
    /// A method rather than a stored color because the variant (Primary, Destructive, ...) is
    /// chosen per call site — accent-tinted dialog / window borders.
    /// </summary>
    public Color AccentBorderFor(ColorSet variant) => Color.Lerp(Border, variant.Base, 0.5f);

    /// <summary>
    /// The <see cref="SelectionFill"/> recipe generalized to any semantic variant: <c>variant.Base</c> @ 14%
    /// (α = 36), source-over the host surface. A method rather than a stored color because the variant
    /// (Primary, Destructive, ...) is chosen per call site, mirroring <see cref="AccentBorderFor"/>.
    /// <c>SelectionFillFor(Primary)</c> equals <see cref="SelectionFill"/> exactly under <see cref="SelectionTint.Accent"/>;
    /// <see cref="SelectionTint.Neutral"/> leaves this recipe on the variant.
    /// </summary>
    public static Color SelectionFillFor(ColorSet variant) => variant.Base.WithAlpha(36);

    /// <summary>
    /// design-system.md §3.4 "subtle" on-fill color for the given semantic variant: the base color
    /// itself in dark mode, or the base darkened 20% (HSL lightness) in light mode — the icon/text
    /// color that reads on that variant's subtle (14%-alpha) fill. A method rather than a stored
    /// color because it depends on both the active <see cref="ThemeManager.Theme"/> mode and the
    /// caller-chosen variant, mirroring <see cref="AccentBorderFor"/>. Used by Alert/Banner's
    /// leading variant glyph.
    /// </summary>
    public static Color SubtleForegroundFor(ColorSet variant) =>
        ThemeManager.Theme == AppTheme.Dark ? variant.Base : ColorHelper.ShiftLightness(variant.Base, -0.20f);

    // ── System constants (design-system.md §3.6) ──
    // Fixed in every theme — they do not vary by accent / mode / palette — but still named so no
    // control writes the literal. Expression-bodied (not init) since nothing ever overrides them.

    /// <summary>Disabled dim applied to content, fills, and borders — a dimmed <see cref="Border"/> reads as <see cref="BorderSubtle"/>.</summary>
    public static float DisabledOpacity => 0.45f;

    /// <summary>
    /// Read-only dim — applied through the SAME single opacity layer as <see cref="DisabledOpacity"/>, but much
    /// closer to full: a read-only control reads as dimmed yet still interactive (focus and hit-testing unaffected),
    /// distinctly less faded than a disabled one.
    /// </summary>
    public static float ReadOnlyOpacity => 0.72f;

    /// <summary>Alpha factor (0..1) of the §6 focus-visible halo.</summary>
    public static float FocusHaloAlpha => 0.25f;

    /// <summary>Width in pixels of the §6 focus-visible halo, drawn outside the control bounds.</summary>
    public static float FocusHaloWidth => 3f;

    /// <summary>Gap in pixels between a form label and the control it labels.</summary>
    public static int FormLabelGap => 6;

    // Per-role scrim constants: fixed black washes that must stay theme-independent (they darken
    // regardless of light/dark mode). Each role keeps its own alpha — they are deliberately not
    // unified (owner-dim 100 vs modal-backdrop 110 are different treatments, not drift).

    /// <summary>~40% black wash over a window blocked by a modal owner dialog (window-shell.md's blocked-owner dim).</summary>
    public static Color ScrimOwnerDim => new(0, 0, 0, 100);

    /// <summary>Dimming scrim of the modal-dialog backdrop, painted over (or composed with) the blurred snapshot.</summary>
    public static Color ScrimModalBackdrop => new(0, 0, 0, 110);

    /// <summary>Over-media scrim plate, hovered — fixed black for glyph legibility over arbitrary slide media.</summary>
    public static Color ScrimMediaHover => new(0, 0, 0, 120);

    /// <summary>Over-media scrim plate at rest.</summary>
    public static Color ScrimMediaRest => new(0, 0, 0, 70);

    // ── Motion durations (design-system.md §7) ──
    // The fixed duration scale. Consumed by a later motion phase — no animation call site reads
    // these yet — but named centrally now so that phase has no literals to invent.

    // Reduced motion (M-27, design-system.md:299-300): every duration below is clamped to 0 through
    // MotionSettings.AnimationsEnabled here, at the single point every §7 consumer already reads
    // live — ambient environment state like the theme itself, not a clamp repeated at each call site.

    /// <summary>90ms — hover fades, glyph color, current-item marker cross-fade.</summary>
    public static float MotionMicroMs => MotionSettings.AnimationsEnabled ? 90f : 0f;

    /// <summary>150ms — check marks, switch thumb.</summary>
    public static float MotionStateMs => MotionSettings.AnimationsEnabled ? 150f : 0f;

    /// <summary>180ms — popovers, menus, tooltips.</summary>
    public static float MotionOpenMs => MotionSettings.AnimationsEnabled ? 180f : 0f;

    /// <summary>240ms — dialogs, drawers, toasts.</summary>
    public static float MotionExpressiveMs => MotionSettings.AnimationsEnabled ? 240f : 0f;

    /// <summary>320ms — sheet and page transitions.</summary>
    public static float MotionLargeMs => MotionSettings.AnimationsEnabled ? 320f : 0f;

    /// <summary>140ms hover fade-out — slower than the 90ms fade-in so it absorbs transient pointer passes.</summary>
    public static float HoverOutMs => MotionSettings.AnimationsEnabled ? 140f : 0f;

    /// <summary>Exit/close durations run this fraction of their matching entrance duration (the "60% law").</summary>
    public static float MotionExitFactor => 0.6f;

    // ── Radii (Radius axis-driven; RadiusButton lets pill go fully circular) ──
    public int RadiusSm { get; init; }
    public int RadiusMd { get; init; }
    public int RadiusLg { get; init; }
    public int RadiusXl { get; init; }

    /// <summary>Border radius for buttons. At Radius.Pill this jumps to 9999 for a fully capsule shape; cards stay at 16.</summary>
    public int RadiusButton { get; init; }

    /// <summary>
    /// The full-circle / capsule radius sentinel (§3.6 fixed constant, not Radius-axis-driven):
    /// large enough to always exceed half the box, then clamped to min(w,h)/2 before Direct2D per §5.
    /// </summary>
    public static int RadiusPill => RadiusTokens.Pill;

    // ── Static spacing scale (Tailwind's gap-1..8) ──
    public int SpacingXs { get; init; }
    public int SpacingSm { get; init; }
    public int SpacingMd { get; init; }
    public int SpacingLg { get; init; }
    public int SpacingXl { get; init; }

    // ── Fixed control spacing (formerly the Cozy density level) ──
    /// <summary>Horizontal padding inside default-sized buttons.</summary>
    public int ButtonPaddingX { get; init; }

    /// <summary>Vertical padding inside default-sized buttons.</summary>
    public int ButtonPaddingY { get; init; }
    public int ButtonPaddingXSm { get; init; }
    public int ButtonPaddingYSm { get; init; }
    public int ButtonPaddingXLg { get; init; }
    public int ButtonPaddingYLg { get; init; }

    /// <summary>Horizontal padding inside input controls (text box, number input, etc.).</summary>
    public int InputPaddingX { get; init; }

    /// <summary>Vertical padding inside input controls.</summary>
    public int InputPaddingY { get; init; }

    /// <summary>Default control row height (button height, input height, table cell height). Drives <see cref="ControlHeight"/>.</summary>
    public int Cell { get; init; }
    public int CellSm { get; init; }
    public int CellLg { get; init; }

    /// <summary>Outer padding for containers like <c>Card</c>.</summary>
    public int ContainerPadding { get; init; }

    /// <summary>Vertical padding inside data-grid / list rows.</summary>
    public int RowPaddingY { get; init; }

    /// <summary>Framework default gap between StackPanel children (the <c>StackGap.Density</c> value).</summary>
    public int StackGap { get; init; }

    // ── Shadow ramp (design-system.md §5) ──
    // The only shadows in the system: cards (Raise1), popovers/menus/tooltips (Raise2), and
    // dialogs/drawers/toasts (Raise3). Buttons and everything else stay flat (§1.2) — there is no
    // button shadow token; the prior ElevationFlat/Low/Medium/High + CardElevationLow/High ramps were
    // vestiges of removed axes with zero consumers and were deleted.
    public System.ReadOnlyMemory<BoxShadow> Raise1 { get; init; }
    public System.ReadOnlyMemory<BoxShadow> Raise2 { get; init; }
    public System.ReadOnlyMemory<BoxShadow> Raise3 { get; init; }

    // ── Typography ──
    public string FontFamily { get; init; } = "Segoe UI";

    /// <summary>
    /// Monospace face for code and tabular data (design-system.md §4): "Cascadia Mono", fixed in
    /// every theme. The DirectWrite text-format layer substitutes Consolas when Cascadia Mono isn't
    /// installed — this token's value never changes at runtime.
    /// </summary>
    public static string FontFamilyMono => "Cascadia Mono";

    // 7-step type ramp (design-system.md §4).
    public float FontSizeCaption { get; init; }
    public float FontSizeSmall { get; init; }
    public float FontSizeBody { get; init; }
    public float FontSizeEmphasis { get; init; }
    public float FontSizeTitle { get; init; }
    public float FontSizeHeading { get; init; }
    public float FontSizeDisplay { get; init; }

    // Legacy aliases (assigned-from the ramp above: Sm=Small, Md=Body, Lg=Title, Xl=Heading) — kept so
    // pre-ramp call sites keep resolving without a rename pass.
    public float FontSizeSm { get; init; }
    public float FontSizeMd { get; init; }
    public float FontSizeLg { get; init; }
    public float FontSizeXl { get; init; }

    public int FontWeightNormal { get; init; }
    public int FontWeightBold { get; init; }

    /// <summary>700 — paired exclusively with <see cref="FontSizeDisplay"/> (stats, empty-state numerals). Never 500 (design-system.md §4: renders inconsistently in GDI/DirectWrite fallback).</summary>
    public int FontWeightDisplay { get; init; }

    // ── Control heights (synonyms of Cell/CellSm/CellLg) ──
    public int ControlHeight { get; init; }
    public int ControlHeightSm { get; init; }
    public int ControlHeightLg { get; init; }

    /// <summary>Height of one row in a dense list (a commit list, a file list): 22 under Default at every
    /// density, the cell less three under Flat.</summary>
    public int ListRowHeight { get; init; }
}
