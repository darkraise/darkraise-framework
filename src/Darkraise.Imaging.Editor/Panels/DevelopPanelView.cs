using System.ComponentModel;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Projects <see cref="DevelopPanelViewModel"/> onto the Develop group (spec §4.3): the sliders of the
/// White Balance, Tone and Presence sections, v0.30's Tone Curve section (a <see cref="CurveEditorControl"/>
/// over the view-model's own curve state, plus parametric and split sliders) and HSL section (eight band
/// sliders behind a Hue/Saturation/Luminance selector), each section a collapsible group of rows.
///
/// <para>The sliders are <see cref="PanelSlider"/>s driven the way
/// <see cref="PropertiesPanelView"/> drives an adjustment form's. <c>ValueChanged</c> fires for a mouse
/// step AND for an arrow key and the framework gives no way to tell them apart by event, which is why
/// both simply preview: an <see cref="Ports.IDocumentDevelopPort"/> is an already-open session with no
/// per-gesture begin or commit, so there is nothing for a drag's edges to bracket.
/// <see cref="Control.IsPressed"/> is read in one place only — <c>RefreshValues</c>, so a write-back
/// never fights a thumb that is still down.</para>
/// </summary>
public static class DevelopPanelView
{
    /// <summary>
    /// Each section's collapse key in <c>PanelLayoutSettings.Collapsed</c> (v0.32, §3.3) is this plus its
    /// caption. Prefixed so a section can never share a key with a whole panel's id.
    /// </summary>
    internal const string SectionKeyPrefix = "develop.";

    private const string WhiteBalanceCaption = "White Balance";
    private const string ToneCurveCaption = "Tone Curve";
    private const string HslCaption = "HSL";
    private const string DetailCaption = "Detail";
    private const string CropCaption = "Crop";
    private const string EffectsCaption = "Effects";
    private const string CurveEditorName = "ToneCurve";
    private const string CurveChannelComboName = "CurveChannel";
    private const string HslModeComboName = "HslMode";
    private const string PowerSwitchPrefix = "power:";

    /// <summary>The Properties panel's own plot size, so a curve reads the same in both places.</summary>
    private const int CurvePlotSize = 200;

    /// <summary>What the picker calls a document's camera-only rendering (spec §4). Not one of
    /// <see cref="DevelopPanelViewModel.CameraProfiles"/>'s own entries -- it is what a null
    /// <see cref="DevelopPanelViewModel.SelectedCameraProfile"/> means.</summary>
    private const string EmbeddedMatrixLabel = "Embedded matrix";

    /// <summary><see cref="Control.Name"/> for the two combos this view can build, so a test can tell
    /// them apart once both are present.</summary>
    private const string CameraProfileComboName = "CameraProfile";
    private const string WhiteBalanceModeComboName = "WhiteBalanceMode";

    /// <summary>The Presets group's caption, and the <see cref="Control.Name"/> its grid and hint line
    /// carry so each can be found without depending on where in the column it sits.</summary>
    private const string PresetsCaption = "Presets";
    private const string PresetGridName = "PresetGrid";
    private const string PresetNoticeName = "PresetNotice";
    private const string PresetEmptyName = "PresetEmpty";
    internal const string PresetEmptyText = "No presets yet.";

    internal const string SaveCurrentAsText = "Save current as…";
    internal const string RenamePresetText = "Rename…";
    internal const string DeletePresetText = "Delete";

    /// <summary>What "Save current as…" offers to capture, and the group each tick-box stands for. ONE
    /// table, so the labels a person ticks and the flags <see cref="DevelopPreset.Capture"/> records can
    /// never drift apart.</summary>
    private static readonly (string Label, DevelopPresetGroups Group)[] CaptureGroups =
    [
        (WhiteBalanceCaption, DevelopPresetGroups.WhiteBalance),
        ("Tone", DevelopPresetGroups.Tone),
        ("Exposure", DevelopPresetGroups.Exposure),
        ("Presence", DevelopPresetGroups.Presence),
        (ToneCurveCaption, DevelopPresetGroups.ToneCurve),
        (HslCaption, DevelopPresetGroups.Hsl),
        (DetailCaption, DevelopPresetGroups.Detail),
        (EffectsCaption, DevelopPresetGroups.Effects),
        ("Camera Profile", DevelopPresetGroups.CameraProfile),
    ];

    /// <summary>The groups whose tick-box starts CLEARED. Exposure joins Camera Profile here on the same
    /// reasoning that gave it its own group: it is a per-photograph correction rather than a look, so a
    /// preset saved with the box left alone should not push one photograph's exposure onto every other
    /// one it is applied to. Someone who genuinely wants a push-two-stops preset still ticks it.</summary>
    private static readonly DevelopPresetGroups ClearedByDefault =
        DevelopPresetGroups.CameraProfile | DevelopPresetGroups.Exposure;

    /// <summary>The label each slider carries, which is also its <see cref="Control.Name"/>.</summary>
    /// <summary>
    /// Two-sided whole numbers show their sign (v0.32, D73): "+12", "−8". Declared before
    /// <see cref="Sections"/>: static initializers run in text order, and the table reads this.
    /// </summary>
    private static readonly ValueFormat SignedWhole = new("", 0, Signed: true);

    // The tracks show what each slider does to the picture, so they are image colours, not theme tokens:
    // a blue-to-amber Temperature track is the same in a light theme as in a dark one.
    private static readonly IReadOnlyList<GradientStop> TemperatureTrack =
    [
        new(0f, Color.FromArgb(0x3D, 0x7B, 0xE0)),
        new(0.5f, Color.FromArgb(0x9A, 0x9A, 0x9A)),
        new(1f, Color.FromArgb(0xE8, 0xA3, 0x3D)),
    ];

    private static readonly IReadOnlyList<GradientStop> TintTrack =
    [
        new(0f, Color.FromArgb(0x4C, 0xB8, 0x60)),
        new(0.5f, Color.FromArgb(0x9A, 0x9A, 0x9A)),
        new(1f, Color.FromArgb(0xD0, 0x4E, 0xD0)),
    ];

    private static readonly IReadOnlyList<GradientStop> ToneTrack =
    [
        new(0f, Color.FromArgb(0x1A, 0x1A, 0x1A)),
        new(1f, Color.FromArgb(0xE6, 0xE6, 0xE6)),
    ];

    private static readonly IReadOnlyList<GradientStop> ColourTrack =
    [
        new(0f, Color.FromArgb(0x80, 0x80, 0x80)),
        new(0.5f, Color.FromArgb(0x9A, 0x8F, 0x86)),
        new(0.62f, Color.FromArgb(0xE0, 0x48, 0x3C)),
        new(0.74f, Color.FromArgb(0xE8, 0xC5, 0x47)),
        new(0.86f, Color.FromArgb(0x4C, 0xB8, 0x60)),
        new(1f, Color.FromArgb(0x3B, 0x7F, 0xE0)),
    ];

    private static readonly Section[] Sections =
    [
        new(
            CropCaption,
            [
                new(
                    "Angle",
                    CropFrameMath.MinAngle,
                    CropFrameMath.MaxAngle,
                    0.01,
                    m => m.CropAngle,
                    (m, v) => m.CropAngle = v,
                    Neutral: 0,
                    new ValueFormat("°", 2, Signed: true)
                ),
            ]
        ),
        new(
            WhiteBalanceCaption,
            [
                new(
                    "Temperature",
                    DevelopPanelViewModel.MinTemperatureK,
                    DevelopPanelViewModel.MaxTemperatureK,
                    50,
                    m => m.TemperatureK,
                    (m, v) => m.TemperatureK = v,
                    // No neutral constant: a temperature is a reading, not an offset.
                    Neutral: null,
                    new ValueFormat("K"),
                    Track: TemperatureTrack
                ),
                new(
                    "Tint",
                    -DevelopPanelViewModel.TintExtent,
                    DevelopPanelViewModel.TintExtent,
                    1,
                    m => m.Tint,
                    (m, v) => m.Tint = v,
                    Neutral: 0,
                    SignedWhole,
                    Track: TintTrack
                ),
            ]
        ),
        new(
            "Tone",
            [
                new(
                    "Exposure",
                    -DevelopPanelViewModel.MaxExposureEv,
                    DevelopPanelViewModel.MaxExposureEv,
                    0.01,
                    m => m.ExposureEv,
                    (m, v) => m.ExposureEv = v,
                    Neutral: 0,
                    new ValueFormat("", 2, Signed: true),
                    Track: ToneTrack,
                    ClippingMap: true
                ),
                Tone("Contrast", m => m.Contrast, (m, v) => m.Contrast = v),
                Tone("Highlights", m => m.Highlights, (m, v) => m.Highlights = v, ToneTrack),
                Tone("Shadows", m => m.Shadows, (m, v) => m.Shadows = v, ToneTrack),
                Tone("Whites", m => m.Whites, (m, v) => m.Whites = v, ToneTrack) with
                {
                    ClippingMap = true,
                },
                Tone("Blacks", m => m.Blacks, (m, v) => m.Blacks = v, ToneTrack) with
                {
                    ClippingMap = true,
                },
            ]
        ),
        new(
            "Presence",
            [
                Tone("Texture", m => m.Texture, (m, v) => m.Texture = v),
                Tone("Clarity", m => m.Clarity, (m, v) => m.Clarity = v),
                Tone("Dehaze", m => m.Dehaze, (m, v) => m.Dehaze = v),
                Tone("Vibrance", m => m.Vibrance, (m, v) => m.Vibrance = v, ColourTrack),
                Tone("Saturation", m => m.Saturation, (m, v) => m.Saturation = v, ColourTrack),
            ]
        ),
        new(
            ToneCurveCaption,
            [
                Tone("Curve Highlights", m => m.CurveHighlights, (m, v) => m.CurveHighlights = v),
                Tone("Curve Lights", m => m.CurveLights, (m, v) => m.CurveLights = v),
                Tone("Curve Darks", m => m.CurveDarks, (m, v) => m.CurveDarks = v),
                Tone("Curve Shadows", m => m.CurveShadows, (m, v) => m.CurveShadows = v),
                Split("Shadow Split", m => m.ShadowSplit, (m, v) => m.ShadowSplit = v),
                Split("Midtone Split", m => m.MidtoneSplit, (m, v) => m.MidtoneSplit = v),
                Split("Highlight Split", m => m.HighlightSplit, (m, v) => m.HighlightSplit = v),
            ]
        ),
        new(
            HslCaption,
            [
                Band("Red", HslBandId.Red),
                Band("Orange", HslBandId.Orange),
                Band("Yellow", HslBandId.Yellow),
                Band("Green", HslBandId.Green),
                Band("Aqua", HslBandId.Aqua),
                Band("Blue", HslBandId.Blue),
                Band("Purple", HslBandId.Purple),
                Band("Magenta", HslBandId.Magenta),
            ]
        ),
        new(
            DetailCaption,
            [],
            [
                new(
                    "Sharpening",
                    [
                        new(
                            "Amount",
                            0,
                            DevelopPanelViewModel.MaxSharpenAmount,
                            1,
                            m => m.SharpenAmount,
                            (m, v) => m.SharpenAmount = v,
                            Neutral: 0,
                            ValueFormat.Plain,
                            Preview: SharpeningPreview.Amount
                        ),
                        new(
                            "Radius",
                            DevelopPanelViewModel.MinSharpenRadius,
                            DevelopPanelViewModel.MaxSharpenRadius,
                            0.1,
                            m => m.SharpenRadius,
                            (m, v) => m.SharpenRadius = v,
                            Neutral: null,
                            new ValueFormat("", 1),
                            Preview: SharpeningPreview.Radius
                        ),
                        new(
                            "Detail",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.SharpenDetail,
                            (m, v) => m.SharpenDetail = v,
                            Neutral: null,
                            ValueFormat.Plain,
                            Preview: SharpeningPreview.Detail
                        ),
                        new(
                            "Masking",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.SharpenMasking,
                            (m, v) => m.SharpenMasking = v,
                            Neutral: 0,
                            ValueFormat.Plain,
                            Preview: SharpeningPreview.Masking
                        ),
                    ]
                ),
                new(
                    "Noise Reduction",
                    [
                        new(
                            "Luminance",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.NoiseLuminance,
                            (m, v) => m.NoiseLuminance = v,
                            Neutral: 0,
                            ValueFormat.Plain
                        ),
                        new(
                            "Luminance Detail",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.NoiseLuminanceDetail,
                            (m, v) => m.NoiseLuminanceDetail = v,
                            Neutral: null,
                            ValueFormat.Plain
                        ),
                        new(
                            "Luminance Contrast",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.NoiseLuminanceContrast,
                            (m, v) => m.NoiseLuminanceContrast = v,
                            Neutral: 0,
                            ValueFormat.Plain
                        ),
                        new(
                            "Color",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.NoiseColor,
                            (m, v) => m.NoiseColor = v,
                            Neutral: 0,
                            ValueFormat.Plain
                        ),
                        new(
                            "Color Detail",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.NoiseColorDetail,
                            (m, v) => m.NoiseColorDetail = v,
                            Neutral: null,
                            ValueFormat.Plain
                        ),
                        new(
                            "Color Smoothness",
                            0,
                            DevelopPanelViewModel.DetailExtent,
                            1,
                            m => m.NoiseColorSmoothness,
                            (m, v) => m.NoiseColorSmoothness = v,
                            Neutral: null,
                            ValueFormat.Plain
                        ),
                    ]
                ),
            ]
        ),
        new(
            EffectsCaption,
            [],
            [
                new(
                    "Post-Crop Vignetting",
                    [
                        Tone("Vignette Amount", m => m.VignetteAmount, (m, v) => m.VignetteAmount = v),
                        new(
                            "Midpoint",
                            0,
                            DevelopPanelViewModel.VignetteExtent,
                            1,
                            m => m.VignetteMidpoint,
                            (m, v) => m.VignetteMidpoint = v,
                            Neutral: 50,
                            ValueFormat.Plain
                        ),
                        Tone("Roundness", m => m.VignetteRoundness, (m, v) => m.VignetteRoundness = v),
                        new(
                            "Feather",
                            0,
                            DevelopPanelViewModel.VignetteExtent,
                            1,
                            m => m.VignetteFeather,
                            (m, v) => m.VignetteFeather = v,
                            Neutral: 50,
                            ValueFormat.Plain
                        ),
                        new(
                            "Vignette Highlights",
                            0,
                            DevelopPanelViewModel.VignetteExtent,
                            1,
                            m => m.VignetteHighlights,
                            (m, v) => m.VignetteHighlights = v,
                            Neutral: 0,
                            ValueFormat.Plain
                        ),
                    ]
                ),
            ]
        ),
    ];

    /// <summary>
    /// Builds the panel, adds it to <paramref name="host"/>, and keeps it in sync with
    /// <paramref name="model"/> until the returned handle is disposed.
    /// </summary>
    /// <param name="presets">
    /// The Presets group's own half (FR-DEV-04, decision D48). Required for the same reason
    /// <c>editInEditor</c> is: an optional one would ship a group with a live list and
    /// nothing behind it.
    /// </param>
    /// <param name="isCollapsed">Whether a section, by its <see cref="SectionKeyPrefix"/> key, was left
    /// closed. Required, like <paramref name="setCollapsed"/>: a panel that forgot its sections' state
    /// would reopen every one on each tab switch.</param>
    /// <param name="setCollapsed">Records a section opened or closed, by the same key.</param>
    /// <param name="host">The panel the develop controls are added to.</param>
    /// <param name="model">The view-model the controls read and write.</param>
    /// <param name="showClippingMap">
    /// Raised true while an Alt-held press on Exposure, Whites or Blacks lasts and false when it ends (spec §7.4).
    /// Null offers no map on any slider.
    /// </param>
    public static IDisposable Attach(
        Panel host,
        DevelopPanelViewModel model,
        DevelopPresetsViewModel presets,
        Func<string, bool> isCollapsed,
        Action<string, bool> setCollapsed,
        Action<bool>? showClippingMap = null
    ) => Attach(host, model, presets, isCollapsed, setCollapsed, readModifiers: null, showClippingMap);

    internal static IDisposable Attach(
        Panel host,
        DevelopPanelViewModel model,
        DevelopPresetsViewModel presets,
        Func<string, bool> isCollapsed,
        Action<string, bool> setCollapsed,
        Func<KeyModifiers>? readModifiers,
        Action<bool>? showClippingMap = null
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(presets);
        ArgumentNullException.ThrowIfNull(isCollapsed);
        ArgumentNullException.ThrowIfNull(setCollapsed);
        return new Attachment(host, model, presets, isCollapsed, setCollapsed, readModifiers, showClippingMap);
    }

    internal static IEnumerable<PanelSlider> SlidersForTest(Panel host) => Descendants<PanelSlider>(host);

    internal static IEnumerable<Label> LabelsForTest(Panel host) => Descendants<Label>(host);

    internal static Button PowerSwitchForTest(Panel host, string caption) =>
        Descendants<Button>(host).Single(b => b.Name == PowerSwitchPrefix + caption);

    /// <summary>The engine section a caption's switch stands for; Crop is geometry and has none.</summary>
    private static DevelopSections SectionFor(string caption) =>
        caption switch
        {
            WhiteBalanceCaption => DevelopSections.WhiteBalance,
            "Tone" => DevelopSections.Tone,
            "Presence" => DevelopSections.Presence,
            ToneCurveCaption => DevelopSections.ToneCurve,
            HslCaption => DevelopSections.Hsl,
            DetailCaption => DevelopSections.Detail,
            EffectsCaption => DevelopSections.Effects,
            _ => DevelopSections.None,
        };

    internal static PanelSlider SliderForTest(Panel host, string label) => SlidersForTest(host).Single(s => s.Name == label);

    /// <summary>The mode dropdown, or null when the document is rendered and
    /// <see cref="DevelopPanelViewModel.ShowsWhiteBalanceModes"/> built no combo at all.</summary>
    internal static ComboBox? WhiteBalanceModeComboForTest(Panel host) =>
        Descendants<ComboBox>(host).SingleOrDefault(c => c.Name == WhiteBalanceModeComboName);

    /// <summary>The camera-profile picker, or null when the document is rendered and
    /// <see cref="DevelopPanelViewModel.ShowsCameraProfiles"/> built no combo at all.</summary>
    internal static ComboBox? CameraProfileComboForTest(Panel host) =>
        Descendants<ComboBox>(host).SingleOrDefault(c => c.Name == CameraProfileComboName);

    internal static CurveEditorControl CurveEditorForTest(Panel host) =>
        Descendants<CurveEditorControl>(host).Single(c => c.Name == CurveEditorName);

    internal static ComboBox CurveChannelComboForTest(Panel host) =>
        Descendants<ComboBox>(host).Single(c => c.Name == CurveChannelComboName);

    internal static ComboBox HslModeComboForTest(Panel host) =>
        Descendants<ComboBox>(host).Single(c => c.Name == HslModeComboName);

    /// <summary>The capture tick-boxes as "Save current as…" would offer them, with their starting
    /// checked state. Exposed so a test can pin that Exposure is offered and starts CLEARED without
    /// driving a modal dialog, which the headless suite has no message loop for.</summary>
    internal static (string Label, DevelopPresetGroups Group, bool Checked)[] CaptureOptionsForTest(bool showsCameraProfiles) =>
        [
            .. CaptureGroups
                .Where(g => g.Group != DevelopPresetGroups.CameraProfile || showsCameraProfiles)
                .Select(g => (g.Label, g.Group, !ClearedByDefault.HasFlag(g.Group))),
        ];

    internal static WrapPanel PresetGridForTest(Panel host) => Descendants<WrapPanel>(host).Single(w => w.Name == PresetGridName);

    internal static IReadOnlyList<PresetThumbnailTile> PresetTilesForTest(Panel host) =>
        [.. Descendants<PresetThumbnailTile>(PresetGridForTest(host))];

    /// <summary>The thumbnails the grid is loading, for tests; a completed task once they are in.</summary>
    internal static Task PresetThumbnailsForTest(IDisposable attachment) => ((Attachment)attachment).ThumbnailsLoading;

    /// <summary>The Presets group's hint line. Present whether or not it has anything to say — a hidden
    /// label is how "nothing to say" is rendered, so a test can assert on both states.</summary>
    internal static Label PresetNoticeForTest(Panel host) => Descendants<Label>(host).Single(l => l.Name == PresetNoticeName);

    internal static Label PresetEmptyForTest(Panel host) => Descendants<Label>(host).Single(l => l.Name == PresetEmptyName);

    internal static ControlRow RowForTest(Panel host, string label) =>
        Descendants<ControlRow>(host).Single(r => r.Name == "row:" + label);

    internal static string[] RowNamesForTest(Panel host, string caption) =>
        [.. Descendants<ControlRow>(SectionForTest(host, caption)).Select(r => r.Name)];

    internal static string[] LabelTextsForTest(Panel host, string caption) =>
        [.. Descendants<Label>(SectionForTest(host, caption)).Select(l => l.Text)];

    internal static Collapsible SectionForTest(Panel host, string caption) =>
        Descendants<Collapsible>(host).Single(c => c.Title == caption);

    internal static IEnumerable<Button> ButtonsForTest(Panel host) => Descendants<Button>(host);

    internal static List<string> SectionCaptionsForTest(Panel host) =>
        Descendants<Collapsible>(host).Select(c => c.Title).ToList();

    internal static PanelSlider SliderInSectionForTest(Panel host, string caption, string label) =>
        Descendants<PanelSlider>(SectionForTest(host, caption)).Single(s => s.Name == label);

    internal static CheckBox CheckBoxForTest(Panel host, string name) => Descendants<CheckBox>(host).Single(c => c.Name == name);

    private static SliderField Tone(
        string label,
        Func<DevelopPanelViewModel, double> get,
        Action<DevelopPanelViewModel, double> set,
        IReadOnlyList<GradientStop>? track = null
    ) =>
        new(
            label,
            -DevelopPanelViewModel.ToneExtent,
            DevelopPanelViewModel.ToneExtent,
            1,
            get,
            set,
            Neutral: 0,
            SignedWhole,
            Track: track
        );

    private static SliderField Split(
        string label,
        Func<DevelopPanelViewModel, double> get,
        Action<DevelopPanelViewModel, double> set
    ) =>
        new(label, DevelopPanelViewModel.MinSplit, DevelopPanelViewModel.MaxSplit, 1, get, set, Neutral: null, ValueFormat.Plain);

    // Reads through the model's HSL mode, so switching the mode and refreshing repoints all eight.
    private static SliderField Band(string label, HslBandId band) =>
        Tone(label, m => m.GetHsl(band), (m, v) => m.SetHsl(band, v));

    private static IEnumerable<T> Descendants<T>(Control control)
        where T : Control
    {
        if (control is T typed)
            yield return typed;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
    }

    private sealed record SliderField(
        string Label,
        double Min,
        double Max,
        double Step,
        Func<DevelopPanelViewModel, double> Get,
        Action<DevelopPanelViewModel, double> Set,
        double? Neutral,
        ValueFormat Format,
        SharpeningPreview Preview = SharpeningPreview.None,
        IReadOnlyList<GradientStop>? Track = null,
        bool ClippingMap = false
    );

    /// <summary>A section's sliders, and optionally named sub-groups below them, each with its own
    /// heading and label column (v0.35's Detail).</summary>
    private sealed record Section(string Caption, SliderField[] Sliders, SliderGroup[]? Groups = null);

    private sealed record SliderGroup(string Heading, SliderField[] Sliders);

    private sealed class Attachment : IDisposable
    {
        private readonly Panel _host;
        private readonly DevelopPanelViewModel _model;
        private readonly DevelopPresetsViewModel _presets;
        private readonly StackPanel _root;
        private readonly WrapPanel _presetGrid;
        private readonly List<PresetThumbnailTile> _presetTiles = [];
        private CancellationTokenSource? _thumbnailCts;
        private bool _thumbnailsPending;
        private readonly Label _presetEmpty;
        private readonly Label _presetNotice;
        private readonly PropertyChangedEventHandler _onModelChanged;
        private readonly PropertyChangedEventHandler _onPresetsChanged;
        private readonly List<Action> _unsubscribe = [];
        private readonly Func<KeyModifiers>? _readModifiers;
        private readonly Action<bool>? _showClippingMap;
        private readonly List<(SliderField Field, PanelSlider Control)> _sliders = [];
        private readonly ComboBox? _whiteBalanceCombo;
        private readonly ComboBox? _cameraProfileCombo;
        private readonly CurveEditorControl? _curveEditor;
        private readonly ComboBox? _curveChannelCombo;
        private readonly ComboBox? _hslModeCombo;
        private readonly List<(CheckBox Box, Func<DevelopPanelViewModel, bool> Get)> _cropChecks = [];
        private readonly List<(Button Button, DevelopSections Section)> _powerSwitches = [];
        private ComboBox? _aspectCombo;
        private Inline? _customAspectRow;

        /// <summary>The camera-profile combo's ONE backing list -- null at index 0 for "Embedded
        /// matrix", every <see cref="DevelopPanelViewModel.CameraProfiles"/> entry after it -- from
        /// which both <see cref="ComboBox.Items"/> and every index lookup are derived, following
        /// `v0.21`'s mode dropdown so the two can never desync.</summary>
        private readonly List<CameraProfileInfo?> _cameraProfileOptions = [];
        private bool _isRefreshing;
        private bool _disposed;

        internal Task ThumbnailsLoading { get; private set; } = Task.CompletedTask;

        public Attachment(
            Panel host,
            DevelopPanelViewModel model,
            DevelopPresetsViewModel presets,
            Func<string, bool> isCollapsed,
            Action<string, bool> setCollapsed,
            Func<KeyModifiers>? readModifiers,
            Action<bool>? showClippingMap
        )
        {
            _host = host;
            _readModifiers = readModifiers;
            _showClippingMap = showClippingMap;
            _model = model;
            _presets = presets;
            _root = new StackPanel { Gap = StackGap.Md };

            // Above every section, per decision D48: a preset is a choice about the whole look, so it
            // belongs before the individual parameters it moves. Built here rather than as a Sections[]
            // entry because that table describes rows of sliders and nothing else.
            _root.Add(Caption(PresetsCaption));
            // Three across the default column (spec 6.5): 76 px tiles and the small gap fill 280 px.
            _presetGrid = new WrapPanel
            {
                Name = PresetGridName,
                HSpacing = ThemeManager.Current.SpacingSm,
                VSpacing = ThemeManager.Current.SpacingSm,
            };
            _root.Add(_presetGrid);
            // In place of the grid while it has no tiles: an empty grid reads as a blank panel rather
            // than as nothing saved yet.
            _presetEmpty = new Label
            {
                Name = PresetEmptyName,
                Text = PresetEmptyText,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            };
            _root.Add(_presetEmpty);
            _presetNotice = new Label
            {
                Name = PresetNoticeName,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
                Wrap = true,
            };
            _root.Add(_presetNotice);
            _root.Add(new Button { Text = SaveCurrentAsText, Command = new RelayCommand(() => _ = SaveCurrentAsync()) });
            RefreshPresets();

            // One collapsible per section (v0.32, §3.3, B11): the panel was about 2,000 px of scrolling with
            // every section open, and a person working on tone has no use for HSL on screen.
            foreach (var section in Sections)
            {
                var body = new StackPanel { Gap = StackGap.Sm };
                if (section.Caption == WhiteBalanceCaption && _model.ShowsCameraProfiles)
                {
                    // Above the mode dropdown, per the brief: a profile replaces the camera's own
                    // matrix, which is a more fundamental choice about the picture's colour than the
                    // white-balance illuminant applied on top of it.
                    _cameraProfileCombo = BuildCameraProfileCombo();
                    body.Add(_cameraProfileCombo);
                }
                if (section.Caption == WhiteBalanceCaption && _model.ShowsWhiteBalanceModes)
                {
                    _whiteBalanceCombo = BuildWhiteBalanceModeCombo();
                    body.Add(_whiteBalanceCombo);
                }
                if (section.Caption == ToneCurveCaption)
                {
                    _curveChannelCombo = BuildCurveChannelCombo();
                    body.Add(_curveChannelCombo);
                    _curveEditor = BuildCurveEditor();
                    body.Add(_curveEditor);
                }
                if (section.Caption == HslCaption)
                {
                    _hslModeCombo = BuildHslModeCombo();
                    body.Add(_hslModeCombo);
                }
                if (section.Caption == CropCaption)
                    body.Add(BuildCropControls());
                if (section.Sliders.Length > 0)
                    body.Add(BuildRows(section.Sliders));
                foreach (var group in section.Groups ?? [])
                {
                    body.Add(Caption(group.Heading));
                    body.Add(BuildRows(group.Sliders));
                }

                string key = SectionKeyPrefix + section.Caption;
                var collapsible = new Collapsible
                {
                    Title = section.Caption,
                    Content = body,
                    IsOpen = !isCollapsed(key),
                    HeaderStyle = CollapsibleHeaderStyle.Caps,
                };
                if (SectionFor(section.Caption) is var switched and not DevelopSections.None)
                    collapsible.HeaderActions = BuildPowerSwitch(section.Caption, switched);
                void OnOpenChanged(bool open) => setCollapsed(key, !open);
                collapsible.OpenChanged += OnOpenChanged;
                _unsubscribe.Add(() => collapsible.OpenChanged -= OnOpenChanged);
                _root.Add(collapsible);
            }
            // Reset and Edit in Editor are on the options bar beside the view switch (v0.32, D82): the
            // panel scrolls as one column, and the button that ends the session must never need a scroll.

            void RepaintPowerSwitches()
            {
                foreach (var (power, section) in _powerSwitches)
                    PaintPower(power, section);
            }

            ThemeManager.TokensChanged += RepaintPowerSwitches;
            _unsubscribe.Add(() => ThemeManager.TokensChanged -= RepaintPowerSwitches);

            _onModelChanged = OnModelPropertyChanged;
            _model.PropertyChanged += _onModelChanged;
            _onPresetsChanged = OnPresetsPropertyChanged;
            _presets.PropertyChanged += _onPresetsChanged;
            _host.Add(_root);
            if (IsShown())
                StartThumbnails();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _thumbnailCts?.Cancel();
            _thumbnailCts?.Dispose();
            _thumbnailCts = null;
            _model.PropertyChanged -= _onModelChanged;
            _presets.PropertyChanged -= _onPresetsChanged;
            // A press still showing a Sharpening preview as the panel goes away has no subscriber left to end it.
            if (_sliders.Any(s => s.Control.IsPreviewing && s.Control.Preview != SharpeningPreview.None))
                _model.SetPreview(SharpeningPreview.None);
            // Likewise a press still showing the clipping map: the canvas would keep the map with nobody to end it.
            if (_sliders.Any(s => s.Control.IsPreviewing && s.Control.ShowsClippingMap))
                _showClippingMap?.Invoke(false);
            foreach (var undo in _unsubscribe)
                undo();
            _unsubscribe.Clear();

            _host.Remove(_root);
        }

        /// <summary>
        /// One preset's tile. Hover previews and leaving restores, as the list's rows did; a click applies;
        /// the row menu is the tile's <see cref="Control.ContextMenu"/>, which a right-click opens and Shift+F10
        /// reaches from the keyboard. Every handler is guarded on <see cref="_disposed"/>: a tile still under
        /// the pointer as the panel goes must not post into a session the person has left.
        /// </summary>
        private PresetThumbnailTile BuildPresetTile(int index)
        {
            var tile = new PresetThumbnailTile
            {
                Caption = _presets.Presets[index].Name,
                Width = EditorMetrics.PresetTileLargeW,
                ContextMenu = BuildPresetMenu(index),
            };
            tile.MouseEntered += () =>
            {
                if (!_disposed)
                    _presets.HoverEnter(index);
            };
            tile.MouseExited += () =>
            {
                if (!_disposed)
                    _presets.HoverLeave();
            };
            tile.Click += () =>
            {
                if (!_disposed)
                    _presets.Apply(index);
            };
            tile.RightClicked += () =>
            {
                if (!_disposed)
                    tile.ContextMenu?.ShowAtControl(tile);
            };
            tile.Painting += StartThumbnails;
            return tile;
        }

        private async Task LoadThumbnailsAsync(PresetThumbnailTile[] tiles, CancellationToken ct)
        {
            bool reported = false;
            for (int i = 0; i < tiles.Length; i++)
            {
                try
                {
                    var picture = await _presets.ThumbnailAsync(i, EditorMetrics.PresetThumbRender, ct).ConfigureAwait(true);
                    if (ct.IsCancellationRequested)
                        return;
                    tiles[i].Thumbnail = picture;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // The grid was rebuilt or the panel went away; these pictures belong to nobody now.
                    return;
                }
                catch (Exception ex)
                {
                    // ThumbnailAsync is expression-bodied, so a throw from building the request surfaces at
                    // the call, not the await. That tile stays blank and the others still load; the host hears of
                    // the first failure only, since a renderer that fails for one preset usually fails for all.
                    if (!reported)
                    {
                        reported = true;
                        _presets.ReportThumbnailFailure(i, ex);
                    }
                }
            }
        }

        private ContextMenu? BuildPresetMenu(int index)
        {
            if (index < 0 || index >= _presets.Presets.Count)
                return null;
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Text = RenamePresetText, Command = new RelayCommand(() => _ = RenameAsync(index)) });
            menu.Items.Add(MenuItem.Separator());
            // No confirmation: FR-DEV-04 asks only that a preset can be deleted, the row says what it
            // does, and a modal over a right-click menu costs more than the mistake does -- a starter
            // preset deleted by accident comes back with the whole folder, and a person's own is one
            // Save current as… away.
            menu.Items.Add(
                new MenuItem
                {
                    Text = DeletePresetText,
                    Variant = SemanticVariant.Destructive,
                    Command = new RelayCommand(() => _presets.Delete(index)),
                }
            );
            return menu;
        }

        /// <summary>
        /// <see cref="DevelopPresetStore.NameError"/> is passed as the validator rather than reimplemented
        /// here: the store owns what makes a name legal, and a second copy would drift from the rules the
        /// save itself enforces.
        /// </summary>
        private async Task RenameAsync(int index)
        {
            if (OwningWindow() is not { } window || index >= _presets.Presets.Count || index < 0)
                return;
            var prompt = new TextPromptDialogViewModel(
                "Rename Preset",
                "Name",
                _presets.Presets[index].Name,
                DevelopPresetStore.NameError
            );
            if (await TextPromptDialog.ShowAsync(window, prompt).ConfigureAwait(true) && !_disposed)
                _presets.Rename(index, prompt.Text);
        }

        private async Task SaveCurrentAsync()
        {
            if (OwningWindow() is not { } window)
                return;
            var prompt = new TextPromptDialogViewModel("Save Preset", "Name", "", DevelopPresetStore.NameError);
            prompt.SetOptions([
                .. OfferedGroups().Select(g => new TextPromptOption(g.Label, !ClearedByDefault.HasFlag(g.Group))),
            ]);
            if (await TextPromptDialog.ShowAsync(window, prompt).ConfigureAwait(true) && !_disposed)
                _presets.SaveCurrentAs(prompt.Text, GroupsFrom(prompt.Options));
        }

        /// <summary>Every group this document can capture. A rendered document has no camera profile to
        /// record, so offering the tick-box would let a person save a slot that selects the embedded
        /// matrix they never chose.</summary>
        private IEnumerable<(string Label, DevelopPresetGroups Group)> OfferedGroups() =>
            CaptureGroups.Where(g => g.Group != DevelopPresetGroups.CameraProfile || _model.ShowsCameraProfiles);

        private static DevelopPresetGroups GroupsFrom(IReadOnlyList<TextPromptOption> options)
        {
            var groups = DevelopPresetGroups.None;
            foreach (var option in options)
                if (option.Checked)
                    groups |= CaptureGroups.First(g => g.Label == option.Label).Group;
            return groups;
        }

        /// <summary>
        /// The window a prompt opens over, or null when this panel is not in one (every headless test).
        /// <c>Control.FindOwnerWindow</c> does exactly this walk but is internal to the framework
        /// assembly, so it cannot be called from here.
        /// </summary>
        private Window? OwningWindow()
        {
            for (Control? control = _host; control is not null; control = control.Parent)
                if (control is Window window)
                    return window;
            return null;
        }

        // A Notice-only change must not touch the tiles: Apply sets the notice from inside a tile's own
        // Click, and rebuilding there would drop the clicked tile's focus and re-render every thumbnail.
        private void OnPresetsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(DevelopPresetsViewModel.Presets))
                RefreshPresets();
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(DevelopPresetsViewModel.Notice))
                RefreshNotice();
        }

        private void RefreshPresets()
        {
            _thumbnailCts?.Cancel();
            _thumbnailCts?.Dispose();
            _thumbnailCts = new CancellationTokenSource();
            foreach (var old in _presetGrid.Children.ToList())
                _presetGrid.Remove(old);
            _presetTiles.Clear();
            for (int i = 0; i < _presets.Presets.Count; i++)
            {
                var tile = BuildPresetTile(i);
                _presetGrid.Add(tile);
                _presetTiles.Add(tile);
            }
            bool anyPreset = _presetTiles.Count > 0;
            _presetGrid.Visible = anyPreset;
            _presetEmpty.Visible = !anyPreset;

            RefreshNotice();

            // A grid nobody can see renders nothing: the load waits until it is on screen, which a tile's first paint
            // also shows, so a collapsed, hidden or folded-away Develop panel costs no renders.
            ThumbnailsLoading = Task.CompletedTask;
            _thumbnailsPending = _presetTiles.Count > 0;
            if (IsShown())
                StartThumbnails();
        }

        private void StartThumbnails()
        {
            if (!_thumbnailsPending || _disposed || _thumbnailCts is not { } cts)
                return;
            _thumbnailsPending = false;
            ThumbnailsLoading = LoadThumbnailsAsync([.. _presetTiles], cts.Token);
        }

        // On screen only once the panel is in its host and every control above the grid is visible: a collapsed group
        // hides its content, and a hidden column or view hides the group.
        private bool IsShown()
        {
            if (_root.Parent is null)
                return false;
            for (Control? control = _presetGrid; control is not null; control = control.Parent)
                if (!control.Visible)
                    return false;
            return true;
        }

        private void RefreshNotice()
        {
            // Hidden rather than blank when there is nothing to say: an empty line still takes the
            // group's gap, which reads as a missing message rather than as no message.
            _presetNotice.Text = _presets.Notice ?? "";
            _presetNotice.Visible = _presets.Notice is not null;
        }

        private ControlRowGroup BuildRows(SliderField[] fields)
        {
            var rows = new ControlRowGroup();
            foreach (var field in fields)
                rows.Add(BuildRow(field));
            rows.AlignLabels();
            return rows;
        }

        private ControlRow BuildRow(SliderField field)
        {
            var slider = new PanelSlider
            {
                Name = field.Label,
                Min = field.Min,
                Max = field.Max,
                Step = field.Step,
                Value = field.Get(_model),
                FillOrigin = field.Neutral,
                TrackStops = field.Track,
                ShowOriginNotch = field.Neutral is not null,
                Preview = field.Preview,
                ShowsClippingMap = field.ClippingMap && _showClippingMap is not null,
                ReadModifiers = _readModifiers ?? (() => CanvasControl.Modifiers.Current),
                StrongRail = true,
            };

            void OnChanged(double value)
            {
                // A write-back from RefreshValues below raises ValueChanged exactly as a person's drag
                // does; without this guard, pushing the model's own value into the control would post it
                // straight back to the session as a fresh edit.
                if (_isRefreshing)
                    return;
                field.Set(_model, value);
                // The model clamps a split against its neighbours. Writing the clamped value back while the
                // thumb is held keeps it where it will land, instead of snapping back on release (B14).
                double landed = field.Get(_model);
                if (landed != value)
                    slider.Value = landed;
                // A typed value or an arrow key is a whole gesture; a drag is one until its release.
                if (!slider.IsPressed)
                    _model.EndGesture();
            }

            void OnDragEnded(double _) => _model.EndGesture();
            void OnDragCancelled() => _model.EndGesture();

            // Built before OnChanged subscribes, so the row's own slider-to-field sync runs first. The other
            // way round, a clamp written back inside OnChanged is followed by that sync with the stale value,
            // and the two write each other back without end.
            var row = ControlRow.ForSliderWithPlainValue(field.Label, slider, field.Format);
            slider.ValueChanged += OnChanged;
            _unsubscribe.Add(() => slider.ValueChanged -= OnChanged);
            slider.DragCompleted += OnDragEnded;
            slider.DragCancelled += OnDragCancelled;
            _unsubscribe.Add(() =>
            {
                slider.DragCompleted -= OnDragEnded;
                slider.DragCancelled -= OnDragCancelled;
            });
            _sliders.Add((field, slider));
            if (field.Preview != SharpeningPreview.None)
            {
                void OnPreviewStarted(SharpeningPreview mode) => _model.SetPreview(mode);
                void OnPreviewEnded() => _model.SetPreview(SharpeningPreview.None);
                slider.PreviewStarted += OnPreviewStarted;
                slider.PreviewEnded += OnPreviewEnded;
                _unsubscribe.Add(() => slider.PreviewStarted -= OnPreviewStarted);
                _unsubscribe.Add(() => slider.PreviewEnded -= OnPreviewEnded);
            }
            if (slider.ShowsClippingMap && _showClippingMap is { } showMap)
            {
                slider.ClippingMapChanged += showMap;
                _unsubscribe.Add(() => slider.ClippingMapChanged -= showMap);
            }
            return row;
        }

        /// <summary>
        /// The mode dropdown, built only when <see cref="DevelopPanelViewModel.ShowsWhiteBalanceModes"/>
        /// is true (presets are camera-referred, spec §3.5) -- following <c>LayersPanelView.BuildStrip</c>'s
        /// own combo: items and the reported index both map through the SAME ordered list,
        /// <see cref="DevelopPanelViewModel.WhiteBalanceModes"/>, and each label comes from
        /// <see cref="LayersPanelView.DisplayNameOf{TEnum}"/> rather than a hand-written array, so an
        /// appended enum member can never desync the combo's items from its index range.
        /// </summary>
        private ComboBox BuildWhiteBalanceModeCombo()
        {
            var combo = new ComboBox { Name = WhiteBalanceModeComboName, Placeholder = WhiteBalanceCaption };
            foreach (var mode in _model.WhiteBalanceModes)
                combo.Items.Add(LayersPanelView.DisplayNameOf(mode));
            combo.SelectedIndex = IndexOfMode(_model.WhiteBalanceMode);

            void OnChanged(int index)
            {
                // A write-back from RefreshValues below raises SelectionChanged exactly as a person's
                // pick does; without this guard, pushing the model's own mode into the control would
                // post it straight back to the session as a fresh edit.
                if (_isRefreshing || index < 0 || index >= _model.WhiteBalanceModes.Count)
                    return;
                _model.WhiteBalanceMode = _model.WhiteBalanceModes[index];
            }

            combo.SelectionChanged += OnChanged;
            _unsubscribe.Add(() => combo.SelectionChanged -= OnChanged);
            return combo;
        }

        private int IndexOfMode(WhiteBalanceMode mode)
        {
            var modes = _model.WhiteBalanceModes;
            for (int i = 0; i < modes.Count; i++)
                if (modes[i] == mode)
                    return i;
            return -1;
        }

        /// <summary>
        /// Built the way <see cref="BuildWhiteBalanceModeCombo"/> is: items and the reported index both
        /// map through the SAME ordered list, <see cref="_cameraProfileOptions"/>, so an appended entry
        /// can never desync the combo's items from its index range. Unlike the mode combo there is no
        /// enum to enumerate, so the list is built here, once, from
        /// <see cref="DevelopPanelViewModel.CameraProfiles"/> with "Embedded matrix" prepended as the
        /// null entry <see cref="DevelopPanelViewModel.SelectedCameraProfile"/> itself uses.
        /// </summary>
        private ComboBox BuildCameraProfileCombo()
        {
            var combo = new ComboBox { Name = CameraProfileComboName, Placeholder = "Camera Profile" };
            _cameraProfileOptions.Add(null);
            _cameraProfileOptions.AddRange(_model.CameraProfiles);
            foreach (var option in _cameraProfileOptions)
                combo.Items.Add(CameraProfileLabel(option));
            combo.SelectedIndex = IndexOfCameraProfile(_model.SelectedCameraProfile);

            void OnChanged(int index)
            {
                // A write-back from RefreshValues below raises SelectionChanged exactly as a person's
                // pick does; without this guard, pushing the model's own selection into the control
                // would post it straight back to the session as a fresh edit.
                if (_isRefreshing || index < 0 || index >= _cameraProfileOptions.Count)
                    return;
                _model.SelectedCameraProfile = _cameraProfileOptions[index];
            }

            combo.SelectionChanged += OnChanged;
            _unsubscribe.Add(() => combo.SelectionChanged -= OnChanged);
            return combo;
        }

        /// <summary>
        /// The control reads and writes the model's <see cref="DevelopPanelViewModel.Curves"/> directly
        /// and repaints itself on every model change, so <see cref="RefreshValues"/> never pushes into
        /// it. That is load-bearing: a reload mid-drag would strand the dragged point.
        /// </summary>
        private CurveEditorControl BuildCurveEditor()
        {
            var control = new CurveEditorControl
            {
                Name = CurveEditorName,
                Model = _model.Curves,
                Width = CurvePlotSize,
                Height = CurvePlotSize,
                Underlay = x => _model.ToneCurve.EvaluateParametric(x),
            };
            void OnEdited() => _model.OnCurveEdited();
            void OnModelChanged(object? sender, PropertyChangedEventArgs e) => control.Invalidate();
            control.Edited += OnEdited;
            control.EditCancelled += OnEdited;
            _model.PropertyChanged += OnModelChanged;
            _unsubscribe.Add(() =>
            {
                control.Edited -= OnEdited;
                control.EditCancelled -= OnEdited;
                _model.PropertyChanged -= OnModelChanged;
            });
            return control;
        }

        private ComboBox BuildCurveChannelCombo()
        {
            var combo = new ComboBox { Name = CurveChannelComboName, Placeholder = "Channel" };
            foreach (var channel in Enum.GetValues<CurveChannel>())
                combo.Items.Add(LayersPanelView.DisplayNameOf(channel));
            combo.SelectedIndex = (int)_model.CurveChannel;

            void OnChanged(int index)
            {
                if (_isRefreshing || index < 0 || index >= Enum.GetValues<CurveChannel>().Length)
                    return;
                _model.CurveChannel = (CurveChannel)index;
                _curveEditor?.Invalidate();
            }

            combo.SelectionChanged += OnChanged;
            _unsubscribe.Add(() => combo.SelectionChanged -= OnChanged);
            return combo;
        }

        private ComboBox BuildHslModeCombo()
        {
            var combo = new ComboBox { Name = HslModeComboName, Placeholder = HslCaption };
            foreach (var mode in _model.HslModes)
                combo.Items.Add(LayersPanelView.DisplayNameOf(mode));
            combo.SelectedIndex = (int)_model.HslMode;

            void OnChanged(int index)
            {
                if (_isRefreshing || index < 0 || index >= _model.HslModes.Count)
                    return;
                _model.HslMode = _model.HslModes[index];
            }

            combo.SelectionChanged += OnChanged;
            _unsubscribe.Add(() => combo.SelectionChanged -= OnChanged);
            return combo;
        }

        private StackPanel BuildCropControls()
        {
            var controls = new StackPanel { Gap = StackGap.Sm };
            controls.Add(CropCheck("Crop Mode", m => m.CropMode, (m, v) => m.CropMode = v));
            var aspectCombo = new ComboBox { Name = "Aspect", Placeholder = "Aspect" };
            foreach (var aspect in CropAspects.Order)
                aspectCombo.Items.Add(CropAspects.Label(aspect));
            aspectCombo.SelectedIndex = CropAspects.Order.IndexOf(_model.CropAspect);

            void OnAspect(int index)
            {
                if (!_isRefreshing && index >= 0)
                    _model.CropAspect = CropAspects.Order[index];
            }

            aspectCombo.SelectionChanged += OnAspect;
            _unsubscribe.Add(() => aspectCombo.SelectionChanged -= OnAspect);
            _aspectCombo = aspectCombo;
            controls.Add(aspectCombo);

            var customWidth = new ValueField(new ValueFormat("", 2))
            {
                Name = "Aspect Width",
                Min = 1,
                Value = 1,
            };
            var customHeight = new ValueField(new ValueFormat("", 2))
            {
                Name = "Aspect Height",
                Min = 1,
                Value = 1,
            };
            void OnCustom(double _)
            {
                if (!_isRefreshing)
                    _model.SetCustomAspect(customWidth.Value, customHeight.Value);
            }
            customWidth.ValueChanged += OnCustom;
            customHeight.ValueChanged += OnCustom;
            _unsubscribe.Add(() =>
            {
                customWidth.ValueChanged -= OnCustom;
                customHeight.ValueChanged -= OnCustom;
            });
            var customRow = new Inline { Name = "Custom Aspect", Gap = StackGap.Xs };
            customRow.Add(new Label { Text = "W" });
            customRow.Add(customWidth);
            customRow.Add(new Label { Text = "H" });
            customRow.Add(customHeight);
            customRow.Visible = _model.CropAspect == AspectPreset.Custom;
            _customAspectRow = customRow;
            controls.Add(customRow);
            controls.Add(CropCheck("Lock Aspect", m => m.CropAspectLocked, (m, v) => m.CropAspectLocked = v));
            controls.Add(
                new Button
                {
                    Name = "Swap Aspect",
                    Text = "Swap",
                    Command = new RelayCommand(_model.SwapCropAspect),
                }
            );
            controls.Add(CropCheck("Straighten", m => m.Straightening, (m, v) => m.Straightening = v));
            controls.Add(
                new Button
                {
                    Name = "Reset Crop",
                    Text = "Reset Crop",
                    Command = new RelayCommand(_model.ResetCrop),
                }
            );
            return controls;
        }

        private Button BuildPowerSwitch(string caption, DevelopSections section)
        {
            var power = new Button
            {
                Name = PowerSwitchPrefix + caption,
                Icon = IconKind.Power,
                Variant = ButtonVariant.Ghost,
                Width = EditorMetrics.SmallIconButton,
                Height = EditorMetrics.SmallIconButton,
                IconSize = EditorMetrics.SmallGlyph,
                Command = new RelayCommand(() => _model.SetSectionEnabled(section, !_model.IsSectionEnabled(section))),
            };
            PaintPower(power, section);
            _powerSwitches.Add((power, section));
            return power;
        }

        // On: the ghost button's own foreground, which follows the theme. Off: the subtle foreground, so a
        // switched-off section reads as dormant at a glance down the column.
        private void PaintPower(Button power, DevelopSections section) =>
            power.IconColor = _model.IsSectionEnabled(section) ? null : ThemeManager.Current.ForegroundSubtle;

        private CheckBox CropCheck(string name, Func<DevelopPanelViewModel, bool> get, Action<DevelopPanelViewModel, bool> set)
        {
            var box = new CheckBox
            {
                Name = name,
                Text = name,
                IsChecked = get(_model),
            };

            void OnToggled(bool value)
            {
                if (!_isRefreshing)
                    set(_model, value);
            }

            box.CheckedChanged += OnToggled;
            _unsubscribe.Add(() => box.CheckedChanged -= OnToggled);
            _cropChecks.Add((box, get));
            return box;
        }

        private static string CameraProfileLabel(CameraProfileInfo? profile) => profile?.ProfileName ?? EmbeddedMatrixLabel;

        private int IndexOfCameraProfile(CameraProfileInfo? profile)
        {
            for (int i = 0; i < _cameraProfileOptions.Count; i++)
                if (_cameraProfileOptions[i] == profile)
                    return i;
            return -1;
        }

        private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e) => RefreshValues();

        /// <summary>
        /// Model to view. Skips whichever slider is under an active mouse drag: writing the clamped
        /// value back into the control a person is holding would fight their thumb.
        /// </summary>
        private void RefreshValues()
        {
            _isRefreshing = true;
            try
            {
                foreach (var (field, control) in _sliders)
                    if (!control.IsPressed)
                        control.Value = field.Get(_model);
                if (_whiteBalanceCombo is { } combo)
                    combo.SelectedIndex = IndexOfMode(_model.WhiteBalanceMode);
                if (_cameraProfileCombo is { } profileCombo)
                    profileCombo.SelectedIndex = IndexOfCameraProfile(_model.SelectedCameraProfile);
                if (_curveChannelCombo is { } channelCombo)
                    channelCombo.SelectedIndex = (int)_model.CurveChannel;
                if (_hslModeCombo is { } modeCombo)
                    modeCombo.SelectedIndex = (int)_model.HslMode;
                foreach (var (box, get) in _cropChecks)
                    box.IsChecked = get(_model);
                if (_aspectCombo is { } aspect)
                    aspect.SelectedIndex = CropAspects.Order.IndexOf(_model.CropAspect);
                if (_customAspectRow is { } customAspect)
                    customAspect.Visible = _model.CropAspect == AspectPreset.Custom;
                foreach (var (power, section) in _powerSwitches)
                    PaintPower(power, section);
            }
            finally
            {
                _isRefreshing = false;
            }
        }

        /// <summary>Heavier than a slider's own label, so the three sections read as sections.</summary>
        private static Label Caption(string text) => new() { Text = text, FontWeight = 600 };
    }
}
