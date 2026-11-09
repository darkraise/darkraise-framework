using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Editor;

// FR-UI-09. Grid/snap/guides are otherwise document or per-call state (SnapTargets is a struct
// SnapSolver.Snap takes per call — Documents/SnapSolver.cs:6); this is the one persisted global.
public enum RulerUnit : byte
{
    Pixels,
    Inches,
    Centimeters,
}

/// <summary>What fills the canvas around the document (spec §7.1).</summary>
public enum CanvasSurround
{
    FollowTheme,
    Black,
    DarkGrey,
    MediumGrey,
    LightGrey,
    Custom,
}

/// <summary>The transparency checkerboard's square: 4, 8 or 16 device pixels (spec §7.1).</summary>
public enum CheckerSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// Reads an unknown <see cref="CheckerSize"/> as Medium, the setting's default, rather than as Small, whose 4 px squares
/// are the costliest to paint.
/// </summary>
public sealed class CheckerSizeJsonConverter() : LenientEnumConverter<CheckerSize>(CheckerSize.Medium);

public sealed record PanelLayoutSettings
{
    // Every member needs the same init-accessor normalizing as DarkfotoSettings.RecentFiles, and for
    // the same reason: once the file carries a panelLayout section at all, System.Text.Json assigns
    // all three of these in one object initializer and passes default for whichever the section omits.
    // PanelLayoutController reads Order in its constructor and Collapsed/Widths on every query.
    private readonly ImmutableDictionary<string, bool> _collapsed = ImmutableDictionary<string, bool>.Empty;
    private readonly ImmutableDictionary<string, double> _widths = ImmutableDictionary<string, double>.Empty;
    private readonly ImmutableArray<string> _order = ImmutableArray<string>.Empty;
    private readonly ImmutableDictionary<string, bool> _visible = ImmutableDictionary<string, bool>.Empty;
    private readonly ImmutableDictionary<string, string> _activeTabs = ImmutableDictionary<string, string>.Empty;

    public ImmutableDictionary<string, bool> Collapsed
    {
        get => _collapsed;
        init => _collapsed = value ?? ImmutableDictionary<string, bool>.Empty;
    }

    public ImmutableDictionary<string, double> Widths
    {
        get => _widths;
        init => _widths = value ?? ImmutableDictionary<string, double>.Empty;
    }

    // FR-UI-08 also persists group order.
    [JsonConverter(typeof(NullAsEmptyArrayConverter<string>))]
    public ImmutableArray<string> Order
    {
        get => _order;
        init => _order = value.IsDefault ? ImmutableArray<string>.Empty : value;
    }

    // Task S7-12c, FR-UI-12 floor. Distinct from Collapsed: a collapsed panel still occupies a strip in
    // the dock; an invisible one does not appear at all. Absence from this map means visible — a panel
    // added since the file was written must not vanish, mirroring the rule Order's own Resolve applies
    // in PanelLayoutController. No consumer until D1 builds the panel host.
    public ImmutableDictionary<string, bool> Visible
    {
        get => _visible;
        init => _visible = value ?? ImmutableDictionary<string, bool>.Empty;
    }

    // Spec §5.3: which tab a tabbed group shows, keyed by the group's id (the Layers/History group under
    // LayersPanelId). Absence means the group's first tab, so a file written before tabs existed opens on Layers.
    public ImmutableDictionary<string, string> ActiveTabs
    {
        get => _activeTabs;
        init => _activeTabs = value ?? ImmutableDictionary<string, string>.Empty;
    }
}

// Task S7-12c, FR-UI-09 floor: rulers/grid/snap/guides configurables with no consumer until D1 builds
// the rendered canvas view. GridSpacingDocumentPx/GridSubdivisions/SnapEnabled name themselves after
// SnapSolver.Snap's own parameters (Documents/SnapSolver.cs) so a future D1 caller reads as the obvious
// wiring rather than a renamed guess.
public sealed record ViewSettings(
    [property: JsonConverter(typeof(LenientEnumConverter<RulerUnit>))] RulerUnit RulerUnits = RulerUnit.Pixels,
    int GridSpacingDocumentPx = 20,
    int GridSubdivisions = 4,
    bool GridVisible = false,
    bool SnapEnabled = true,
    bool GuidesVisible = true,
    // Added in v0.15. CommandId.ToggleRulers had existed since v0.4 with nothing to toggle: the other
    // five view settings were all here and this one was not, which is why the rulers had no persisted
    // visibility to read. Defaults ON, unlike the grid, because a ruler is chrome a person expects to
    // find rather than an overlay they ask for.
    bool RulersVisible = true
)
{
    private readonly int _gridSpacingDocumentPx = ClampGridSpacing(GridSpacingDocumentPx);
    private readonly int _gridSubdivisions = ClampGridSubdivisions(GridSubdivisions);

    public int GridSpacingDocumentPx
    {
        get => _gridSpacingDocumentPx;
        init => _gridSpacingDocumentPx = ClampGridSpacing(value);
    }

    public int GridSubdivisions
    {
        get => _gridSubdivisions;
        init => _gridSubdivisions = ClampGridSubdivisions(value);
    }

    // Spec §7.1, init members beside the positional ones so no constructor call changes. A file without them loads
    // these defaults; an unknown enum name falls back to the enum's first member, as everywhere in this file, except
    // CheckerSize, whose first member is the costliest to paint.
    [JsonConverter(typeof(LenientEnumConverter<CanvasSurround>))]
    public CanvasSurround Surround { get; init; }

    // The custom surround, one byte per channel like every other colour in this file. Mid grey until one is chosen.
    public byte CustomSurroundR { get; init; } = 0x80;

    public byte CustomSurroundG { get; init; } = 0x80;

    public byte CustomSurroundB { get; init; } = 0x80;

    [JsonConverter(typeof(CheckerSizeJsonConverter))]
    public CheckerSize CheckerSize { get; init; } = CheckerSize.Medium;

    // On by default: it only ever shows above 800 %, where a person is placing individual pixels.
    public bool PixelGrid { get; init; } = true;

    // A settings file without the key loads with the slice outlines on.
    public bool SlicesVisible { get; init; } = true;

    /// <summary>A spacing below one document pixel has no meaning and would spin SnapSolver's grid candidates.</summary>
    public static int ClampGridSpacing(int value) => Math.Max(1, value);

    /// <summary>Fewer than one subdivision would divide a grid cell into nothing.</summary>
    public static int ClampGridSubdivisions(int value) => Math.Max(1, value);
}

// Task S7-12c, FR-COLR-03 / FR-FILE-12 floor. Intended as ExportAsViewModel's opening state, but no
// consumer until D1 constructs the export dialog — ExportAsViewModel's initialColorMode/initialMetadata
// parameters are the seam, and nothing passes them today. ExportColorMode and MetadataPolicy stay
// per-export fields on ExportSettings itself (Formats/Export/ExportSettings.cs, Formats/FormatTypes.cs),
// so this default is only ever an opening value and never overrides an export already in flight.
public sealed record ExportDefaultsSettings(
    [property: JsonConverter(typeof(LenientEnumConverter<ExportColorMode>))]
        ExportColorMode ColorMode = ExportColorMode.ConvertToSRgb,
    [property: JsonConverter(typeof(LenientEnumConverter<MetadataPolicy>))] MetadataPolicy Metadata = MetadataPolicy.Preserve
);

public sealed record ToolOptionsSettings
{
    // Every member needs the same init-accessor normalizing as DarkfotoSettings' sections, and for
    // the same reason: once the file carries a toolOptions section at all, System.Text.Json assigns
    // every one of them in one object initializer and passes null for whichever the section omits.
    private readonly BrushOptions _brush = new();
    private readonly BrushOptions _pencil = new();
    private readonly CloneToolOptions _clone = new();
    private readonly BrushOptions _eraser = new();
    private readonly WandOptions _wand = new();
    private readonly RoundedMarqueeOptions _roundedMarquee = new();
    private readonly QuickMaskSettings _quickMask = new();
    private readonly CropOptions _crop = new();
    private readonly MoveOptions _move = new();
    private readonly TextOptions _text = new();
    private readonly ShapeOptions _shape = new();
    private readonly BucketOptions _bucket = new();
    private readonly GradientOptions _gradient = new();
    private readonly SpotHealToolOptions _spotHeal = new();
    private readonly CloneToolOptions _healingBrush = new();

    public BrushOptions Brush
    {
        get => _brush;
        init => _brush = value ?? new();
    }

    // Its own slot beside Brush, for the reason Eraser's comment gives just below: the pencil rides the
    // brush's chord but is a different tool, and sharing the slot would hand it whatever size the brush
    // was left at on the next launch. Hardness rides along unused - PencilApplier never reads it - which
    // costs four bytes of settings and keeps every BrushOptions slot the same shape.
    public BrushOptions Pencil
    {
        get => _pencil;
        init => _pencil = value ?? new();
    }

    // A field of its own, distinct from Brush: BrushOptionsViewModel is reused for the eraser
    // (ToolManager's own comment explains why it is one view-model per tool rather than a shared
    // instance), and sharing this slot too would silently give the eraser whatever size the brush
    // was left at on the next launch.
    public BrushOptions Eraser
    {
        get => _eraser;
        init => _eraser = value ?? new();
    }

    // Its own slot, and a shape of its own rather than a bare BrushOptions: the clone stamp carries the
    // four brush fields AND the two mode toggles FR-TOOL-07 names, and nothing else should share either.
    public CloneToolOptions CloneStamp
    {
        get => _clone;
        init => _clone = value ?? new();
    }

    public WandOptions Wand
    {
        get => _wand;
        init => _wand = value ?? new();
    }

    public RoundedMarqueeOptions RoundedMarquee
    {
        get => _roundedMarquee;
        init => _roundedMarquee = value ?? new();
    }

    // FR-SEL-08: Quick Mask overlay colour/opacity, Task S7-12.
    public QuickMaskSettings QuickMask
    {
        get => _quickMask;
        init => _quickMask = value ?? new();
    }

    // Its own slot, distinct from every other section, for the same reason Eraser has its own slot
    // beside Brush: nothing else should ever share it.
    public CropOptions Crop
    {
        get => _crop;
        init => _crop = value ?? new();
    }

    // Its own slot, for the same reason Crop (just above) has one: nothing else should ever share it.
    public MoveOptions Move
    {
        get => _move;
        init => _move = value ?? new();
    }

    public TextOptions Text
    {
        get => _text;
        init => _text = value ?? new();
    }

    public ShapeOptions Shape
    {
        get => _shape;
        init => _shape = value ?? new();
    }

    // Two slots rather than one, even though the pair shares the G chord: they are separate tools with
    // separate options, and the reason Eraser has its own slot beside Brush applies exactly.
    public BucketOptions Bucket
    {
        get => _bucket;
        init => _bucket = value ?? new();
    }

    public GradientOptions Gradient
    {
        get => _gradient;
        init => _gradient = value ?? new();
    }

    // A shape of its own, like CloneStamp's: the brush fields spot heal uses AND its Sample All Layers.
    public SpotHealToolOptions SpotHeal
    {
        get => _spotHeal;
        init => _spotHeal = value ?? new();
    }

    // The clone stamp's shape in a slot of its own: the healing brush is a different tool with its own size
    // and modes, and sharing CloneStamp would hand each whatever the other was left at.
    public CloneToolOptions HealingBrush
    {
        get => _healingBrush;
        init => _healingBrush = value ?? new();
    }
}

public sealed record BrushOptions(double Size = 20, double Hardness = 1.0, double Opacity = 1.0, double Flow = 1.0);

/// <summary>FR-TOOL-07: the clone stamp's brush half plus its two modes. Aligned defaults on, matching
/// Photoshop, so a first-time retouch keeps its offset across strokes rather than snapping back.</summary>
public sealed record CloneToolOptions
{
    private readonly BrushOptions _brush = new();

    public BrushOptions Brush
    {
        get => _brush;
        init => _brush = value ?? new();
    }

    public bool Aligned { get; init; } = true;
    public bool SampleAllLayers { get; init; }
}

/// <summary>
/// Spot heal (FR-TOOL-08). Opacity and Flow ride along in the BrushOptions unused, as Hardness does in
/// the pencil's slot: a heal is always whole, and every brush-family slot keeps the same shape.
/// </summary>
public sealed record SpotHealToolOptions
{
    private readonly BrushOptions _brush = new();

    public BrushOptions Brush
    {
        get => _brush;
        init => _brush = value ?? new();
    }

    public bool SampleAllLayers { get; init; }
}

public sealed record WandOptions(int Tolerance = 32, bool Contiguous = true, bool SampleAllLayers = false);

/// <summary>The Rounded Rectangle Marquee's corner radius, in document pixels.</summary>
public sealed record RoundedMarqueeOptions(double Radius = 16);

// Photoshop-standard red at 50% opacity — the well-known default for this overlay.
public sealed record QuickMaskSettings(byte R = 255, byte G = 0, byte B = 0, double Opacity = 0.5)
{
    private readonly double _opacity = ClampOpacity(Opacity);

    public double Opacity
    {
        get => _opacity;
        init => _opacity = ClampOpacity(value);
    }

    public static double ClampOpacity(double value) => Math.Clamp(value, 0.0, 1.0);
}

// DeleteCroppedPixels defaults to false by owner ruling: a crop keeps the pixels outside the frame so
// Reveal All can bring them back, even after save and reopen, rather than discarding them the moment
// the user commits the crop.
public sealed record CropOptions(
    [property: JsonConverter(typeof(LenientEnumConverter<AspectPreset>))] AspectPreset Preset = AspectPreset.Free,
    double CustomWidth = 1.0,
    double CustomHeight = 1.0,
    bool DeleteCroppedPixels = false,
    bool StraightenMode = false,
    bool Portrait = false
);

// Off by default so an existing selection survives an accidental click until the person opts in.
public sealed record MoveOptions(bool AutoSelect = false);

// FR-TXT-02's eight properties, flattened for JSON. The colour is four bytes rather than a nested
// record because every other colour in this file already is, and LineHeightFactor is a plain double
// where zero means automatic - the same encoding TextOptionsViewModel exposes, so the settings file
// and the strip agree without a converter between them.
public sealed record TextOptions(
    string FontFamily = "Segoe UI",
    double SizePt = 24.0,
    ushort Weight = 400,
    [property: JsonConverter(typeof(LenientEnumConverter<FontStyle>))] FontStyle Style = FontStyle.Normal,
    byte ColorR = 0,
    byte ColorG = 0,
    byte ColorB = 0,
    byte ColorA = 255,
    [property: JsonConverter(typeof(LenientEnumConverter<TextAlignment>))] TextAlignment Alignment = TextAlignment.Left,
    double LineHeightFactor = 0.0,
    double TrackingPerMille = 0.0
);

/// <summary>
/// The Shapes tool's remembered options (v0.14). Colours are stored as separate byte channels rather
/// than a packed value for the reason <see cref="TextOptions"/> does the same: a settings file a person
/// may open and read is easier to make sense of one channel at a time.
/// </summary>
/// <summary>
/// FR-TOOL-06's paint bucket. Tolerance is authored on the 0..255 scale a person sees; the command
/// scales it to the document's own depth, which is why nothing here knows about 16-bit.
/// </summary>
public sealed record BucketOptions(
    int Tolerance = 32,
    bool Contiguous = true,
    bool AntiAlias = true,
    bool SampleAllLayers = false,
    double Opacity = 1.0
)
{
    private readonly int _tolerance = Math.Clamp(Tolerance, 0, 255);
    private readonly double _opacity = Math.Clamp(Opacity, 0.0, 1.0);

    public int Tolerance
    {
        get => _tolerance;
        init => _tolerance = Math.Clamp(value, 0, 255);
    }

    public double Opacity
    {
        get => _opacity;
        init => _opacity = Math.Clamp(value, 0.0, 1.0);
    }
}

/// <summary>
/// FR-TOOL-06's gradient tool.
///
/// <para><b>The colour stops are deliberately absent.</b> Until the stop editor exists the tool's
/// gradient runs foreground to background, and both of those are live tool colours rather than
/// persisted settings — so there is nothing here to store. An authored stop list arrives with the
/// editor, which is the version that first gives anyone a way to change them.</para>
///
/// <para>Dither defaults ON: FR-TOOL-06's acceptance is that gradients "show no visible banding on
/// 8-bit sRGB thanks to dithering", so the setting that satisfies it should not need finding.</para>
/// </summary>
public sealed record GradientOptions(
    [property: JsonConverter(typeof(LenientEnumConverter<GradientShape>))] GradientShape Shape = GradientShape.Linear,
    bool Reverse = false,
    bool Dither = true,
    double Opacity = 1.0,
    ImmutableArray<GradientColorStopSetting> ColorStops = default,
    ImmutableArray<GradientAlphaStopSetting> AlphaStops = default
)
{
    private readonly double _opacity = Math.Clamp(Opacity, 0.0, 1.0);
    private readonly ImmutableArray<GradientColorStopSetting> _colorStops = Normalize(ColorStops);
    private readonly ImmutableArray<GradientAlphaStopSetting> _alphaStops = Normalize(AlphaStops);

    public double Opacity
    {
        get => _opacity;
        init => _opacity = Math.Clamp(value, 0.0, 1.0);
    }

    /// <summary>
    /// EMPTY means "the default gradient" — foreground to background, resolved from the live tool
    /// colours at drag time. That is a real state rather than a missing one: until someone opens the
    /// editor there are no authored stops to store, and storing a snapshot of the foreground instead
    /// would freeze a colour the person expects to keep changing.
    /// </summary>
    [JsonConverter(typeof(NullAsEmptyArrayConverter<GradientColorStopSetting>))]
    public ImmutableArray<GradientColorStopSetting> ColorStops
    {
        get => _colorStops;
        init => _colorStops = Normalize(value);
    }

    /// <inheritdoc cref="ColorStops"/>
    [JsonConverter(typeof(NullAsEmptyArrayConverter<GradientAlphaStopSetting>))]
    public ImmutableArray<GradientAlphaStopSetting> AlphaStops
    {
        get => _alphaStops;
        init => _alphaStops = Normalize(value);
    }

    // A default ImmutableArray is a struct whose backing array is null and throws on any LINQ call —
    // the same hazard RecentFiles normalizes for, and System.Text.Json hands one over for any property
    // the file omits.
    private static ImmutableArray<T> Normalize<T>(ImmutableArray<T> value) => value.IsDefault ? ImmutableArray<T>.Empty : value;
}

/// <summary>One persisted colour stop. Position and midpoint are 0..1; the colour is plain bytes.</summary>
public sealed record GradientColorStopSetting(
    double Position = 0.0,
    byte R = 0,
    byte G = 0,
    byte B = 0,
    byte A = 255,
    double Midpoint = 0.5
);

/// <summary>One persisted alpha stop, on the track the engine keeps independent of the colours.</summary>
public sealed record GradientAlphaStopSetting(double Position = 0.0, double Alpha = 1.0, double Midpoint = 0.5);

public sealed record ShapeOptions(
    [property: JsonConverter(typeof(LenientEnumConverter<ShapeKind>))] ShapeKind Kind = ShapeKind.Rectangle,
    byte FillR = 0,
    byte FillG = 0,
    byte FillB = 0,
    byte FillA = 255,
    bool HasFill = true,
    byte StrokeR = 0,
    byte StrokeG = 0,
    byte StrokeB = 0,
    byte StrokeA = 255,
    bool HasStroke = false,
    double StrokeWidth = 2.0,
    double CornerRadius = 0.0
);
