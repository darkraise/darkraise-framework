namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The single home of the editor's pixel sizes, in logical pixels (DIPs), and of the few colours that must contrast
/// with the picture rather than with the theme. View sources take sizes from here, never from literals; the
/// <c>EditorMetricsUsageTests</c> scan holds that. Sizes sit about 10 to 15 percent under the framework's own because
/// the application's zoom scales the whole interface, and icon-only buttons are square.
/// </summary>
public static class EditorMetrics
{
    // ── Chrome ──
    public const int StripHeight = 36;
    public const int RailWidth = 40;
    public const int ToolSlot = 30;
    public const int RailSeparator = 18;
    public const int RailAccentBarWidth = 2;
    public const int RailAccentBarLength = 14;
    public const int VariantMark = 5;
    public const int VariantMarkInset = 3;
    public const int IconButton = 24;
    public const int SmallIconButton = 20;
    public const int Glyph = 16;
    public const int SmallGlyph = 14;
    public const int ChipSize = 17;
    public const int TipPreview = 22;
    public const int StatusHeight = 22;
    public const int ProgressLine = 2;
    public const int ProgressBarWidth = 120;
    public const int ProgressBarHeight = 4;
    public const int RulerThickness = 16;
    public const int IconStripWidth = 40;
    public const int FlyoutWidth = 280;
    public const int SearchWidth = 560;

    /// <summary>
    /// An options strip's scrub field: wide enough for "Tolerance 255" and "Hardness 100%" side by side at the small
    /// type step, and still narrower than the label, 72 px slider and 56 px field the pair it replaced took.
    /// </summary>
    public const int OptionScrubWidth = 112;

    /// <summary>The Type strip's leading and tracking fields, which hold "0.00" and a few digits.</summary>
    public const int TypeMetricFieldWidth = 48;

    /// <summary>A retouch tool's tooltip illustration, sized to sit inside a rich tooltip's content box.</summary>
    public const int RetouchDrawingWidth = 248;

    public const int RetouchDrawingHeight = 56;

    // ── Panels ──
    public const int PanelWidth = 280;
    public const int PanelMinWidth = 220;
    public const int PanelHeaderHeight = 30;
    public const int FieldHeight = 22;
    public const int DevelopRowHeight = 24;

    /// <summary>An adjustment tile in the Adjustments panel's three-column grid (spec §6.4).</summary>
    public const int AdjustmentTileHeight = 54;

    /// <summary>A preset tile in the Adjustments panel's row: four across the default column.</summary>
    public const int PresetTileSmallW = 56;

    /// <summary>A preset tile in the Develop panel's grid: three across the default column.</summary>
    public const int PresetTileLargeW = 76;

    public const int PresetTileImageH = 44;
    public const int PresetCaptionH = 16;

    /// <summary>The long edge a preset thumbnail is rendered at: twice the large tile, for 200% displays.</summary>
    public const int PresetThumbRender = 128;

    /// <summary>The gradient bar along each axis of the Properties panel's curve plot (spec §6.4).</summary>
    public const int CurveAxisBar = 6;

    /// <summary>The colour dot before a curve channel's name, and the gap between the two.</summary>
    public const int CurveChannelDot = 6;

    public const int CurveChannelDotGap = 5;

    /// <summary>The checker square's side behind a layer thumbnail, in device-independent pixels.</summary>
    public const int LayerThumbChecker = 4;

    /// <summary>The Develop histogram's plot; its info row below is <see cref="StatusHeight"/>.</summary>
    public const int DevelopHistogramH = 88;

    /// <summary>The side of a histogram corner's clipping triangle.</summary>
    public const int ClipTriangle = 8;

    // ── Layers ──
    public const int LayerRowSmall = 24;
    public const int LayerRowMedium = 30;
    public const int LayerRowLarge = 48;

    /// <summary>The Slices list's fixed height, so a long list scrolls inside the panel instead of growing it.</summary>
    public const int SlicesListHeight = 192;
    public const int ThumbSmallW = 20;
    public const int ThumbSmallH = 15;
    public const int ThumbMediumW = 28;
    public const int ThumbMediumH = 21;
    public const int ThumbLargeW = 56;
    public const int ThumbLargeH = 42;

    /// <summary>The bitmap size a small or medium row's thumbnail is rendered at; the engine cache keys on it.</summary>
    public const int ThumbRenderSmall = 32;

    /// <summary>The bitmap size a large row's thumbnail is rendered at.</summary>
    public const int ThumbRenderLarge = 64;

    /// <summary>The Histogram panel's plot (spec §6.2).</summary>
    public const int HistogramPlotHeight = 96;

    /// <summary>The Navigator tab's box; the document is fitted inside it.</summary>
    public const int NavigatorHeight = 150;

    /// <summary>The long edge the Navigator's composite thumbnail renders at: about the panel's width.</summary>
    public const int NavigatorRender = 256;

    // ── Dialogs and the Color panel ──

    /// <summary>A number field that shares a row with its partner (width and height, a pair of offsets).</summary>
    public const int DialogNumberWidth = 96;

    /// <summary>A size dialog's unit combo, wide enough for "Centimeters".</summary>
    public const int DialogUnitWidth = 110;

    public const int GradientStripWidth = 380;
    public const int ColorWell = 28;
    public const int ColorWells = 44;
    public const int ColorSquare = 180;
    public const int HueStripWidth = 20;
    public const int HexFieldWidth = 100;

    /// <summary>A stepperless R, G, B, H, S or L field; three and their letters fit the column on one row.</summary>
    public const int ChannelFieldWidth = 44;

    /// <summary>A recent colour's swatch in the Color panel's row of recents.</summary>
    public const int RecentSwatch = 18;

    // ── On-canvas plates: the readout beside the cursor and the compare badge ──

    /// <summary>The plates' type. Segoe UI's default figures are tabular, so a value keeps its width as it changes.</summary>
    public const string PlateFont = "Segoe UI";

    public const int ReadoutFontSize = 11;
    public const int ReadoutLineHeight = 15;
    public const int ReadoutPadX = 6;
    public const int ReadoutPadY = 4;

    /// <summary>Between the readout's label column and its value column.</summary>
    public const int ReadoutColumnGap = 8;

    /// <summary>How far the readout keeps from the cursor, so it never sits under it.</summary>
    public const int ReadoutCursorGap = 16;

    public const int ReadoutRadius = 3;
    public const int BadgeFontSize = 12;
    public const int BadgePadX = 8;
    public const int BadgePadY = 4;

    /// <summary>The compare badge's inset from the viewport's top and side edges.</summary>
    public const int BadgeMargin = 12;

    public const int BadgeRadius = 4;

    /// <summary>The side of a selected slice's resize handle on the canvas.</summary>
    public const int SliceHandle = 7;

    // ── Colours that contrast with the picture, not the theme ──

    /// <summary>Guide cyan: a hue photographs almost never contain, so a guide stays findable over any picture.</summary>
    public static readonly Color GuideInk = new(0x00, 0xBC, 0xE6);

    /// <summary>The marching ants' two passes, dark under light, so the boundary shows over both.</summary>
    public static readonly Color AntsDark = new(0x00, 0x00, 0x00);

    public static readonly Color AntsLight = new(0xFF, 0xFF, 0xFF);

    /// <summary>The plate under on-canvas text (readouts, the compare badge): black at 85%.</summary>
    public static readonly Color ReadoutPlate = new(0x00, 0x00, 0x00, 0xD9);

    public static readonly Color ReadoutText = new(0xFF, 0xFF, 0xFF);
}
