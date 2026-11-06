using System.Runtime.CompilerServices;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The headless half of the Develop panel (spec §4.3): the sliders of White Balance, Tone and Presence,
/// and v0.30's Tone Curve and HSL, over an open <see cref="IDocumentDevelopPort"/>. Every setter rebuilds the whole
/// <see cref="DevelopParameters"/> record and previews it, so a second slider always starts from the
/// first one's value rather than silently undoing it.
///
/// <para><b>No coalescing here, and none in the engine either.</b> Develop runs on
/// <see cref="Darkraise.Imaging.Documents.InteractiveSession{TValue}"/>, whose UpdateAsync posts every
/// value through Document.PreviewInteractiveAsync with no latest-wins slot -- that slot belongs to the
/// non-generic InteractiveSession serving the brush. What this path guarantees instead is ORDER:
/// PreviewInteractiveAsync runs on the serial writer lane, so the last post always lands last. That is
/// what makes a hover-leave restore safe, and it is why a panel that batched values of its own would
/// still be wrong -- it could lose the drag's final resting position, which is the one value that has
/// to survive.</para>
/// </summary>
public sealed class DevelopPanelViewModel : ObservableObject
{
    /// <summary>The bounds <see cref="DevelopParameters.Validate"/> enforces, clamped to here so the
    /// panel can never post a record the engine rejects.</summary>
    public const double MinTemperatureK = 2000;
    public const double MaxTemperatureK = 50000;
    public const double TintExtent = 150;
    public const double MaxExposureEv = 5;
    public const double ToneExtent = 100;
    public const double MinSplit = ToneCurveSettings.MinSplit;
    public const double MaxSplit = ToneCurveSettings.MaxSplit;
    public const double SplitGap = ToneCurveSettings.MinSplitGap;
    public const double MaxSharpenAmount = SharpeningSettings.MaxAmount;
    public const double MinSharpenRadius = SharpeningSettings.MinRadius;
    public const double MaxSharpenRadius = SharpeningSettings.MaxRadius;
    public const double DetailExtent = 100;

    public const double VignetteExtent = 100;

    /// <summary>The property name every HSL slider change is raised under; the view refreshes all
    /// sliders on any change, so one name serves the eight.</summary>
    public const string HslPropertyName = "Hsl";

    /// <summary>The property name a section switch is raised under; the view repaints every switch on it.</summary>
    public const string SectionsPropertyName = "DisabledSections";

    private readonly IDocumentDevelopPort _port;
    private readonly Action<Exception>? _onFault;
    private readonly DevelopCameraReading? _reading;
    private readonly IReadOnlyList<CameraProfileInfo> _cameraProfiles;
    private readonly DevelopPanelUiState _ui;

    /// <summary>The profile Reset returns to: the first INSTALLED entry <see cref="CameraProfiles"/>
    /// reports, since the store sorts Adobe Standard first (spec §3.5), or null (Embedded matrix) when
    /// there is no match at all. Computed once, like <see cref="_cameraProfiles"/> itself.
    ///
    /// <para>An empty <see cref="CameraProfileInfo.Path"/> is what excludes the missing-profile
    /// placeholder, which <c>EngineAdapters.CameraProfilesFor</c> appends for this document's own
    /// unresolved selection and every real entry gets from the file it was indexed from. That row is
    /// not a match the store reported, so it was never what "the auto-selected profile" meant -- and
    /// on a document whose camera matches nothing else it is the ONLY row, which made it the Reset
    /// target by accident. Its <see cref="CameraProfileInfo.Length"/> is coerced to 0 and
    /// <c>CameraProfileStore.Candidates</c> prefilters on an EXACT length, so adopting it would have
    /// persisted an identity no later scan could ever resolve, even once the .dcp came back.</para>
    /// </summary>
    private readonly CameraProfileInfo? _autoSelectedCameraProfile;
    private DevelopParameters _current;

    internal ToneCurveSettings ToneCurve => _current.ToneCurve;

    /// <param name="onFault">
    /// Where a failed preview goes. The setters below are fire-and-forget by design, so without this a
    /// failure has nowhere to arrive: a property setter never passes through CommandDispatcher's
    /// onError. Null leaves the previous behaviour, which is why every existing call site still
    /// compiles -- but the shipped shell passes the window's reporter.
    /// </param>
    /// <param name="ui">The panel's per-document choices (HSL mode, curve channel), or null for a
    /// fresh set.</param>
    /// <param name="port">The open develop session the panel previews through.</param>
    /// <param name="undo">Develop's undo for this session (D137); the coordinator passes the document session's own. Null gives
    /// the panel one of its own, for a panel built without a coordinator.</param>
    public DevelopPanelViewModel(
        IDocumentDevelopPort port,
        Action<Exception>? onFault = null,
        DevelopPanelUiState? ui = null,
        DevelopUndoStack? undo = null
    )
    {
        ArgumentNullException.ThrowIfNull(port);
        _port = port;
        _undo = undo ?? new DevelopUndoStack();
        _onFault = onFault;
        _ui = ui ?? new DevelopPanelUiState();
        _current = port.Current;
        _crop = port.Crop;
        _cropMode = port.CropMode;
        _reading = port.CameraReading;
        _cameraProfiles = port.CameraProfiles;
        _autoSelectedCameraProfile = _cameraProfiles.FirstOrDefault(p => p.Path.Length > 0);
        Curves.ActiveChannel = _ui.CurveChannel;
        LoadCurves();

        // First entry into Develop, on a document with a match and nothing chosen yet: auto-select
        // spec §3.5's own default so the picker's initial state matches what the picture is about to
        // render through. Gated on IsFirstDevelopEntry rather than firing on every construction --
        // that flag is false the moment ANYTHING has been committed or the document has been saved and
        // reopened with a develop section, which is exactly what stops this from re-asserting itself
        // over a person's own deliberately-kept Embedded-matrix choice on a later re-entry.
        if (port.IsFirstDevelopEntry && _current.CameraProfileId is null && _autoSelectedCameraProfile is { } auto)
        {
            Apply(
                _current with
                {
                    CameraProfileId = auto.ContentHash,
                    CameraProfileBytes = auto.Length,
                },
                nameof(SelectedCameraProfile)
            );
        }

        // The default profile a first entry picks is where the session starts, not a step to undo.
        _gestureStart = null;
    }

    /// <summary>Whether this document has a camera to name illuminants for. Presets are camera-referred,
    /// so a rendered document keeps the two bare sliders (spec §3.5).</summary>
    public bool ShowsWhiteBalanceModes => _reading is not null;

    /// <summary>Whether this document has a camera to pick a profile for -- the same gate as
    /// <see cref="ShowsWhiteBalanceModes"/>, since a rendered document has no camera profiles to offer
    /// either (spec §4).</summary>
    public bool ShowsCameraProfiles => _reading is not null;

    /// <summary>Every profile that matches this document's camera, Adobe Standard first, or empty for a
    /// rendered document. "Embedded matrix" is not one of these -- it is what <see cref="SelectedCameraProfile"/>
    /// reads as null, following <see cref="WhiteBalanceModes"/>'s own shape of listing only the real
    /// choices and leaving the fallback to the type.</summary>
    public IReadOnlyList<CameraProfileInfo> CameraProfiles => _cameraProfiles;

    /// <summary>
    /// The profile this document currently renders through, or null for "Embedded matrix". A stored
    /// identity that does not match any entry in <see cref="CameraProfiles"/> -- the document's profile
    /// is not installed on this machine -- still resolves here: <see cref="IDocumentDevelopPort.CameraProfiles"/>
    /// carries a placeholder entry for exactly that case, so this reads it back as unavailable rather
    /// than silently reporting null or some other profile.
    /// </summary>
    public CameraProfileInfo? SelectedCameraProfile
    {
        get => _current.CameraProfileId is { Length: > 0 } id ? _cameraProfiles.FirstOrDefault(p => p.ContentHash == id) : null;
        set =>
            AsOneGesture(() =>
                Apply(
                    _current with
                    {
                        CameraProfileId = value?.ContentHash,
                        // The missing-profile placeholder keeps whatever length is already stored rather
                        // than taking value.Length: its own Length is coerced to 0 (there is nothing real
                        // to report), and CameraProfileStore.Candidates filters on an EXACT length match,
                        // so persisting that 0 would permanently strand an identity a stored null would
                        // still have found by searching the whole pool. Anything else takes value's own
                        // Length, the real, freshly-resolved one.
                        //
                        // ⚠ The test is WHAT THE ROW IS, never whether the identity changed. An empty Path
                        // is exactly what makes a row the placeholder -- CameraProfileStore indexes every
                        // real entry with its file's full name, and EngineAdapters.CameraProfilesFor is
                        // the only producer of an empty one. Keying this on identity-equality instead left
                        // the corruption two clicks away: the picker prepends "Embedded matrix", so
                        // choosing that and then the placeholder again arrives here as a CHANGED identity
                        // and took the coerced 0.
                        CameraProfileBytes = value is { Path.Length: 0 } ? _current.CameraProfileBytes : value?.Length,
                    },
                    nameof(SelectedCameraProfile)
                )
            );
    }

    public IReadOnlyList<WhiteBalanceMode> WhiteBalanceModes { get; } = Enum.GetValues<WhiteBalanceMode>();

    public WhiteBalanceMode WhiteBalanceMode
    {
        get => _current.WhiteBalance.Mode;
        set
        {
            // Choosing Custom seeds from what the boxes SHOW, exactly as ApplyWhiteBalance does for a
            // slider touch. Writing the mode alone would drop the displayed reading and re-derive the
            // stored 6500 K default, lurching the picture on a gesture that asked for no change.
            // Every other mode resolves its own numbers and must keep the stored fields untouched.
            var wb =
                value == WhiteBalanceMode.Custom
                    ? _current.WhiteBalance with
                    {
                        TemperatureK = TemperatureK,
                        Tint = Tint,
                        Mode = value,
                    }
                    : _current.WhiteBalance with
                    {
                        Mode = value,
                    };
            AsOneGesture(() => Apply(_current with { WhiteBalance = wb }, nameof(WhiteBalanceMode)));
        }
    }

    public double TemperatureK
    {
        get =>
            _current.WhiteBalance.Mode == WhiteBalanceMode.AsShot && _reading is { } reading
                ? reading.TemperatureK
                : _current.WhiteBalance.ResolvedTemperatureK;
        set => ApplyWhiteBalance(wb => wb with { TemperatureK = Math.Clamp(value, MinTemperatureK, MaxTemperatureK) });
    }

    public double Tint
    {
        get =>
            _current.WhiteBalance.Mode == WhiteBalanceMode.AsShot && _reading is { } reading
                ? reading.Tint
                : _current.WhiteBalance.ResolvedTint;
        set => ApplyWhiteBalance(wb => wb with { Tint = Math.Clamp(value, -TintExtent, TintExtent) });
    }

    public double ExposureEv
    {
        get => _current.Tone.ExposureEv;
        set => ApplyTone(tone => tone with { ExposureEv = Math.Clamp(value, -MaxExposureEv, MaxExposureEv) });
    }

    public double Contrast
    {
        get => _current.Tone.Contrast;
        set => ApplyTone(tone => tone with { Contrast = ClampTone(value) });
    }

    public double Highlights
    {
        get => _current.Tone.Highlights;
        set => ApplyTone(tone => tone with { Highlights = ClampTone(value) });
    }

    public double Shadows
    {
        get => _current.Tone.Shadows;
        set => ApplyTone(tone => tone with { Shadows = ClampTone(value) });
    }

    public double Whites
    {
        get => _current.Tone.Whites;
        set => ApplyTone(tone => tone with { Whites = ClampTone(value) });
    }

    public double Blacks
    {
        get => _current.Tone.Blacks;
        set => ApplyTone(tone => tone with { Blacks = ClampTone(value) });
    }

    public double Vibrance
    {
        get => _current.Presence.Vibrance;
        set => ApplyPresence(p => p with { Vibrance = ClampTone(value) });
    }

    public double Saturation
    {
        get => _current.Presence.Saturation;
        set => ApplyPresence(p => p with { Saturation = ClampTone(value) });
    }

    public double Clarity
    {
        get => _current.Presence.Clarity;
        set => ApplyPresence(p => p with { Clarity = ClampTone(value) });
    }

    public double Dehaze
    {
        get => _current.Presence.Dehaze;
        set => ApplyPresence(p => p with { Dehaze = ClampTone(value) });
    }

    public double Texture
    {
        get => _current.Presence.Texture;
        set => ApplyPresence(p => p with { Texture = ClampTone(value) });
    }

    public double SharpenAmount
    {
        get => _current.Detail.Sharpening.Amount;
        set => ApplySharpening(s => s with { Amount = Math.Clamp(value, 0, MaxSharpenAmount) });
    }

    public double SharpenRadius
    {
        get => _current.Detail.Sharpening.Radius;
        set => ApplySharpening(s => s with { Radius = Math.Clamp(value, MinSharpenRadius, MaxSharpenRadius) });
    }

    public double SharpenDetail
    {
        get => _current.Detail.Sharpening.Detail;
        set => ApplySharpening(s => s with { Detail = Math.Clamp(value, 0, DetailExtent) });
    }

    public double SharpenMasking
    {
        get => _current.Detail.Sharpening.Masking;
        set => ApplySharpening(s => s with { Masking = Math.Clamp(value, 0, DetailExtent) });
    }

    public double NoiseLuminance
    {
        get => _current.Detail.NoiseReduction.Luminance;
        set => ApplyNoiseReduction(n => n with { Luminance = Math.Clamp(value, 0, DetailExtent) });
    }

    public double NoiseColor
    {
        get => _current.Detail.NoiseReduction.Color;
        set => ApplyNoiseReduction(n => n with { Color = Math.Clamp(value, 0, DetailExtent) });
    }

    public double NoiseLuminanceDetail
    {
        get => _current.Detail.NoiseReduction.LuminanceDetail;
        set => ApplyNoiseReduction(n => n with { LuminanceDetail = Math.Clamp(value, 0, DetailExtent) });
    }

    public double NoiseLuminanceContrast
    {
        get => _current.Detail.NoiseReduction.LuminanceContrast;
        set => ApplyNoiseReduction(n => n with { LuminanceContrast = Math.Clamp(value, 0, DetailExtent) });
    }

    public double NoiseColorDetail
    {
        get => _current.Detail.NoiseReduction.ColorDetail;
        set => ApplyNoiseReduction(n => n with { ColorDetail = Math.Clamp(value, 0, DetailExtent) });
    }

    public double NoiseColorSmoothness
    {
        get => _current.Detail.NoiseReduction.ColorSmoothness;
        set => ApplyNoiseReduction(n => n with { ColorSmoothness = Math.Clamp(value, 0, DetailExtent) });
    }

    /// <summary>Shows one Sharpening control's grey analysis, or the photograph again for None (D124).
    /// Fire-and-forget like every setter here, so a failure goes to the panel's fault reporter.</summary>
    public void SetPreview(SharpeningPreview mode)
    {
        var update = _port.SetPreviewAsync(mode);
        if (_onFault is { } onFault)
            _ = update.ContinueWith(
                t =>
                {
                    if (t.Exception is { } ex)
                        onFault(ex.GetBaseException());
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
    }

    /// <summary>
    /// The curve editor's own state, which <c>CurveEditorControl</c> reads and writes directly.
    /// Reloaded only by <see cref="LoadCurves"/> on construction, <see cref="Adopt"/>,
    /// <see cref="RestoreApplied"/> and <see cref="Reset"/>, never on a property refresh:
    /// <c>CurveModel.LoadFrom</c> issues fresh point ids, so a reload during a drag would strand the
    /// dragged id and freeze the gesture.
    /// </summary>
    public CurvesEditorState Curves { get; } = new();

    public CurveChannel CurveChannel
    {
        get => Curves.ActiveChannel;
        set
        {
            if (Curves.ActiveChannel == value)
                return;
            Curves.ActiveChannel = value;
            _ui.CurveChannel = value;
            Raise();
        }
    }

    /// <summary>What the curve control's Edited and EditCancelled both call. Cancelled too: the
    /// control rolls its model back on Escape without raising Edited, so without this the preview would
    /// keep the abandoned drag.</summary>
    public void OnCurveEdited() =>
        AsOneGesture(() =>
            Apply(
                _current with
                {
                    ToneCurve = _current.ToneCurve with
                    {
                        Composite = ToDevelop(Curves.Composite),
                        Red = ToDevelop(Curves.Red),
                        Green = ToDevelop(Curves.Green),
                        Blue = ToDevelop(Curves.Blue),
                    },
                },
                nameof(Curves)
            )
        );

    public double CurveHighlights
    {
        get => _current.ToneCurve.Highlights;
        set => ApplyToneCurve(t => t with { Highlights = ClampTone(value) });
    }

    public double CurveLights
    {
        get => _current.ToneCurve.Lights;
        set => ApplyToneCurve(t => t with { Lights = ClampTone(value) });
    }

    public double CurveDarks
    {
        get => _current.ToneCurve.Darks;
        set => ApplyToneCurve(t => t with { Darks = ClampTone(value) });
    }

    public double CurveShadows
    {
        get => _current.ToneCurve.Shadows;
        set => ApplyToneCurve(t => t with { Shadows = ClampTone(value) });
    }

    // Each split stops against its neighbour rather than passing it, so the posted record is always
    // valid and a drag never throws in the person's face.
    public double ShadowSplit
    {
        get => _current.ToneCurve.ShadowSplit;
        set => ApplyToneCurve(t => t with { ShadowSplit = Math.Clamp(value, MinSplit, t.MidtoneSplit - SplitGap) });
    }

    public double MidtoneSplit
    {
        get => _current.ToneCurve.MidtoneSplit;
        set =>
            ApplyToneCurve(t =>
                t with
                {
                    MidtoneSplit = Math.Clamp(value, t.ShadowSplit + SplitGap, t.HighlightSplit - SplitGap),
                }
            );
    }

    public double HighlightSplit
    {
        get => _current.ToneCurve.HighlightSplit;
        set => ApplyToneCurve(t => t with { HighlightSplit = Math.Clamp(value, t.MidtoneSplit + SplitGap, MaxSplit) });
    }

    public IReadOnlyList<HslMode> HslModes { get; } = Enum.GetValues<HslMode>();

    public HslMode HslMode
    {
        get => _ui.HslMode;
        set
        {
            if (_ui.HslMode == value)
                return;
            _ui.HslMode = value;
            Raise();
        }
    }

    public double GetHsl(HslBandId band)
    {
        var b = _current.Hsl.Band(band);
        return HslMode switch
        {
            HslMode.Saturation => b.Saturation,
            HslMode.Luminance => b.Luminance,
            _ => b.Hue,
        };
    }

    public void SetHsl(HslBandId band, double value)
    {
        double v = ClampTone(value);
        var b = _current.Hsl.Band(band);
        var next = HslMode switch
        {
            HslMode.Saturation => b with { Saturation = v },
            HslMode.Luminance => b with { Luminance = v },
            _ => b with { Hue = v },
        };
        Apply(_current with { Hsl = _current.Hsl.With(band, next) }, HslPropertyName);
    }

    /// <summary>
    /// Back to <see cref="DevelopParameters.Defaults"/>, white-balance mode included: Defaults is
    /// <see cref="WhiteBalanceMode.AsShot"/>, which is what restores the byte-for-byte passthrough
    /// entering Develop starts from.
    ///
    /// <para>The camera profile is the one exception to "Defaults": it goes back to
    /// <see cref="_autoSelectedCameraProfile"/> rather than to Defaults' own null, because for a raw
    /// document with a match the natural starting point spec §3.5 defines is that auto-selected
    /// profile, not Embedded matrix.</para>
    /// </summary>
    public void Reset()
    {
        var target = DevelopParameters.Defaults with
        {
            CameraProfileId = _autoSelectedCameraProfile?.ContentHash,
            CameraProfileBytes = _autoSelectedCameraProfile?.Length,
        };
        AsOneGesture(() =>
        {
            if (!Post(target))
                return;
            LoadCurves();
            RaiseAll();
        });
    }

    /// <summary>The parameters this session actually holds — what a preview must be restored TO.
    ///
    /// <para>Exposed because the preset browser needs it and must NOT read
    /// <see cref="IDocumentDevelopPort.Current"/> instead: the adapter assigns that only after its own
    /// await, so it can lag a slider drag that has already finished, and a restore built from it would
    /// silently discard that drag.</para></summary>
    public DevelopParameters Session => _current;

    /// <summary>A thumbnail of <paramref name="parameters"/> over this session's picture (spec §7.3), or null
    /// when the port has none. Previews nothing and leaves <see cref="Session"/> alone.</summary>
    public Task<ThumbnailBitmap?> RenderThumbnailAsync(DevelopParameters parameters, int maxSize, CancellationToken ct) =>
        _port.RenderThumbnailAsync(parameters, maxSize, ct);

    private readonly DevelopUndoStack _undo;

    // The value the gesture in progress started from; null between gestures. A scrub's intermediate values are never
    // recorded: only this start is, when the gesture ends having changed something (spec §3.4).
    private DevelopUndoEntry? _gestureStart;

    private DevelopUndoEntry CurrentEntry => new(_current, _crop);

    /// <summary>True when Develop's undo has a step to take; what the shell's Undo predicate asks inside Develop.</summary>
    public bool CanRestoreApplied => _undo.CanUndo;

    /// <summary>True when Develop's redo has a step to take.</summary>
    public bool CanRedoApplied => _undo.CanRedo;

    /// <summary>Posts <paramref name="p"/> without adopting it. Used for hover preview: the session's
    /// own value is untouched, so <see cref="Restore"/> is always exact.</summary>
    public void Preview(DevelopParameters p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p != _current)
            PostRaw(p);
    }

    /// <summary>Puts the session's own parameters back on the canvas. Safe to call when nothing is
    /// previewed — it posts the value already showing, which the engine treats as any other revision.
    /// Called on hover-leave, and on every path that must abandon a preview.</summary>
    public void Restore() => PostRaw(_current);

    /// <summary>Takes <paramref name="p"/> as the session's parameters, posts it ONCE, and moves every
    /// slider, as one step of Develop's undo.
    ///
    /// <para><b>Posts unconditionally, unlike every slider setter.</b> Those go through
    /// <see cref="Post"/>, whose equality gate stops a clamped slider held past its end from posting the
    /// same value forever. That gate is wrong here: a hover preview may be standing on the canvas, and
    /// it is by definition a value the session does NOT hold — so applying a preset whose result equals
    /// the session's own parameters would post nothing and leave the hovered picture on screen as
    /// though it had been applied.</para></summary>
    public void Adopt(DevelopParameters p)
    {
        ArgumentNullException.ThrowIfNull(p);
        AsOneGesture(() =>
        {
            _current = p;
            LoadCurves();
            PostRaw(p);
            RaiseAll();
        });
    }

    /// <summary>
    /// Develop's undo (D137): ends the gesture in progress, then puts back the value the last one started from, through the
    /// path a gesture posts on, keeping crop mode and the preview as they are. False with nothing to undo, which is when the
    /// shell says so.
    /// </summary>
    public bool RestoreApplied()
    {
        EndGesture();
        if (_undo.Undo(CurrentEntry) is not { } previous)
            return false;
        Put(previous);
        return true;
    }

    /// <summary>Develop's redo: the step <see cref="RestoreApplied"/> last took back. False with nothing to redo.</summary>
    public bool RedoApplied()
    {
        EndGesture();
        if (_undo.Redo(CurrentEntry) is not { } next)
            return false;
        Put(next);
        return true;
    }

    /// <summary>
    /// Ends the gesture in progress, recording the value it started from when it changed anything. A slider's release, a
    /// typed value, an arrow key and a crop frame's release call it; every discrete change calls it for itself.
    /// </summary>
    public void EndGesture()
    {
        if (_gestureStart is not { } start)
            return;
        _gestureStart = null;
        if (start == CurrentEntry)
            return;
        _undo.Push(start);
        Raise(nameof(CanRestoreApplied));
        Raise(nameof(CanRedoApplied));
    }

    private void OpenGesture() => _gestureStart ??= CurrentEntry;

    private void AsOneGesture(Action change)
    {
        EndGesture();
        OpenGesture();
        change();
        EndGesture();
    }

    // Posts without the equality gate, for the reason Adopt gives, and opens no gesture: an undo is not an edit.
    private void Put(DevelopUndoEntry entry)
    {
        _current = entry.Parameters;
        LoadCurves();
        PostRaw(entry.Parameters);
        if (entry.Crop is { } crop && crop != _crop)
            PostCrop(crop, _cropMode);
        _gestureStart = null;
        RaiseAll();
        Raise(nameof(CanRestoreApplied));
        Raise(nameof(CanRedoApplied));
    }

    /// <summary>Whether <paramref name="section"/> renders (spec §6.5, §7.2). Read from the session's own
    /// record, so a preset, a restore or a reset that moves it is reflected.</summary>
    public bool IsSectionEnabled(DevelopSections section) => (_current.DisabledSections & section) == 0;

    /// <summary>Switches a section on or off, keeping its values, as one step of Develop's undo (through <see cref="Adopt"/>).</summary>
    public void SetSectionEnabled(DevelopSections section, bool enabled)
    {
        var next = enabled ? _current.DisabledSections & ~section : _current.DisabledSections | section;
        if (next == _current.DisabledSections)
            return;
        Adopt(_current with { DisabledSections = next });
    }

    /// <summary>Posts without the equality gate <see cref="Post"/> applies and without touching
    /// <see cref="_current"/> — a preview is by definition a value the session does not hold, and a
    /// restore must go out even when the record it restores to is the one already recorded.</summary>
    private void PostRaw(DevelopParameters next)
    {
        var update = _port.UpdateAsync(next);
        if (_onFault is { } onFault)
            _ = update.ContinueWith(
                t =>
                {
                    if (t.Exception is { } ex)
                        onFault(ex.GetBaseException());
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
    }

    private DevelopCrop _crop;
    private bool _cropMode;
    private DevelopCrop? _cropAtModeStart;
    private bool _straightening;

    /// <summary>Raised once the newest change of crop mode has reached the canvas, which is when the canvas
    /// has its new size and can be refitted. False when that change was refused and the canvas kept its size.</summary>
    public event Action<bool>? CropModeSettled;

    public SizeI OrientedSize => _port.OrientedSize;

    public DevelopCrop Crop => _crop;

    public bool CropMode
    {
        get => _cropMode;
        set
        {
            if (value == _cropMode)
                return;
            if (value)
                _cropAtModeStart = _crop;
            else
                ApplyCrop();
            if (value)
                PostCrop(_crop, true);
        }
    }

    public double CropAngle
    {
        get => _crop.AngleDegrees;
        set
        {
            double angle = CropFrameMath.ClampAngle(value);
            if (angle == _crop.AngleDegrees)
                return;
            _cropAtModeStart ??= _crop;
            PostCrop(new DevelopCrop(angle, CropFrameMath.ShrinkToFit(OrientedSize, angle, _crop.Frame)), true);
        }
    }

    public bool Straightening
    {
        get => _straightening;
        set
        {
            if (value == _straightening)
                return;
            _straightening = value;
            Raise();
            if (value)
                CropMode = true;
        }
    }

    public AspectPreset CropAspect
    {
        get => _ui.CropAspect;
        set =>
            AsOneGesture(() =>
            {
                if (value == AspectPreset.Custom)
                    _ui.CustomRatio = _crop.Frame.Width / _crop.Frame.Height;
                _ui.CropAspect = value;
                Raise(nameof(CropAspect));
                Raise(nameof(CropRatio));
                // Spec §3.5: editing Aspect enters crop mode, locked or not.
                if (!FitToRatio())
                    CropMode = true;
            });
    }

    public bool CropAspectLocked
    {
        get => _ui.CropAspectLocked;
        set =>
            AsOneGesture(() =>
            {
                _ui.CropAspectLocked = value;
                Raise(nameof(CropAspectLocked));
                Raise(nameof(CropRatio));
                FitToRatio();
            });
    }

    /// <summary>The locked width-over-height, or null when the aspect is free.</summary>
    public double? CropRatio
    {
        get
        {
            if (!_ui.CropAspectLocked || _ui.CropAspect == AspectPreset.Free)
                return null;
            double ratio = _ui.CropAspect switch
            {
                AspectPreset.Original => (double)OrientedSize.Width / OrientedSize.Height,
                AspectPreset.Custom => _ui.CustomRatio,
                var preset => CropAspects.FixedRatio(preset) ?? 1,
            };
            return _ui.CropPortrait ? 1 / ratio : ratio;
        }
    }

    public void SwapCropAspect() =>
        AsOneGesture(() =>
        {
            _ui.CropPortrait = !_ui.CropPortrait;
            Raise(nameof(CropRatio));
            FitToRatio();
        });

    /// <summary>Custom's typed proportions, width over height (D140).</summary>
    public void SetCustomAspect(double width, double height)
    {
        if (width <= 0 || height <= 0)
            return;
        AsOneGesture(() =>
        {
            _ui.CustomRatio = width / height;
            _ui.CropAspect = AspectPreset.Custom;
            Raise(nameof(CropAspect));
            Raise(nameof(CropRatio));
            FitToRatio();
        });
    }

    /// <summary>A frame and angle from the crop controller, already kept inside the photograph.</summary>
    public void SetCrop(double angle, RectD frame)
    {
        _cropAtModeStart ??= _crop;
        PostCrop(new DevelopCrop(CropFrameMath.ClampAngle(angle), frame), true);
    }

    /// <summary>Leaves crop mode keeping the frame (Enter, R, the toggle). A frame moved in this crop
    /// mode is snapped to whole pixels; an untouched one keeps its edges, so entering and leaving does
    /// not nudge a crop the editor made.</summary>
    public void ApplyCrop()
    {
        EndGesture();
        var frame = _crop == _cropAtModeStart ? _crop.Frame : CropFrameMath.SnapInward(_crop.Frame);
        _cropAtModeStart = null;
        _straightening = false;
        Raise(nameof(Straightening));
        PostCrop(_crop with { Frame = frame }, false);
        // Leaving crop mode is never recorded (spec §3.4), so its snap joins the step that moved the frame.
        _gestureStart = null;
    }

    /// <summary>Esc: the frame and angle from when crop mode opened.</summary>
    public void CancelCrop() =>
        AsOneGesture(() =>
        {
            var back = _cropAtModeStart ?? _crop;
            _cropAtModeStart = null;
            _straightening = false;
            Raise(nameof(Straightening));
            PostCrop(back, false);
        });

    public void ResetCrop() =>
        AsOneGesture(() =>
        {
            _cropAtModeStart ??= _crop;
            var whole = CropFrameMath.Whole(OrientedSize);
            PostCrop(new DevelopCrop(0, CropRatio is { } r ? CropFrameMath.WithRatio(whole, r) : whole), _cropMode);
        });

    private bool FitToRatio()
    {
        if (CropRatio is not { } r)
            return false;
        _cropAtModeStart ??= _crop;
        PostCrop(
            _crop with
            {
                Frame = CropFrameMath.ShrinkToFit(OrientedSize, _crop.AngleDegrees, CropFrameMath.WithRatio(_crop.Frame, r)),
            },
            true
        );
        return true;
    }

    private void PostCrop(DevelopCrop crop, bool cropMode)
    {
        OpenGesture();
        bool modeChanged = cropMode != _cropMode;
        _crop = crop;
        _cropMode = cropMode;
        Raise(nameof(Crop));
        Raise(nameof(CropAngle));
        if (modeChanged)
        {
            _cropModeChanges++;
            Raise(nameof(CropMode));
        }
        _ = PostCropAsync(crop, cropMode, modeChanged, _cropModeChanges);
    }

    private int _cropModeChanges;

    // Awaited inside, unlike the parameter posts, because the refit must wait for the canvas to have
    // its new size; the fault is routed exactly as Post routes a parameter fault.
    private async Task PostCropAsync(DevelopCrop crop, bool cropMode, bool modeChanged, int modeChange)
    {
        try
        {
            await _port.UpdateCropAsync(crop, cropMode).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // A refused crop mode (a square beyond DocumentLimits) must not leave the panel claiming it.
            if (modeChanged && _cropMode == cropMode)
            {
                _cropMode = !cropMode;
                Raise(nameof(CropMode));
            }
            _onFault?.Invoke(ex);
            if (modeChanged && modeChange == _cropModeChanges)
                CropModeSettled?.Invoke(false);
            return;
        }
        // Only the newest of overlapping changes settles: the canvas is not at its final size before then.
        if (modeChanged && modeChange == _cropModeChanges)
            CropModeSettled?.Invoke(true);
    }

    public double VignetteAmount
    {
        get => _current.Effects.Vignette.Amount;
        set => ApplyVignette(v => v with { Amount = ClampTone(value) });
    }

    public double VignetteMidpoint
    {
        get => _current.Effects.Vignette.Midpoint;
        set => ApplyVignette(v => v with { Midpoint = Math.Clamp(value, 0, VignetteExtent) });
    }

    public double VignetteRoundness
    {
        get => _current.Effects.Vignette.Roundness;
        set => ApplyVignette(v => v with { Roundness = ClampTone(value) });
    }

    public double VignetteFeather
    {
        get => _current.Effects.Vignette.Feather;
        set => ApplyVignette(v => v with { Feather = Math.Clamp(value, 0, VignetteExtent) });
    }

    public double VignetteHighlights
    {
        get => _current.Effects.Vignette.Highlights;
        set => ApplyVignette(v => v with { Highlights = Math.Clamp(value, 0, VignetteExtent) });
    }

    private void ApplyVignette(Func<VignetteSettings, VignetteSettings> change, [CallerMemberName] string? name = null) =>
        Apply(_current with { Effects = _current.Effects with { Vignette = change(_current.Effects.Vignette) } }, name);

    /// <summary>Raises change notification for every slider at once, for the two entry points that can
    /// move all of them. Named rather than inlined so both stay in step when a parameter is added.</summary>
    private void RaiseAll()
    {
        foreach (
            string name in (string[])
                [
                    nameof(WhiteBalanceMode),
                    nameof(TemperatureK),
                    nameof(Tint),
                    nameof(ExposureEv),
                    nameof(Contrast),
                    nameof(Highlights),
                    nameof(Shadows),
                    nameof(Whites),
                    nameof(Blacks),
                    nameof(Vibrance),
                    nameof(Saturation),
                    nameof(Clarity),
                    nameof(Dehaze),
                    nameof(Texture),
                    nameof(SharpenAmount),
                    nameof(SharpenRadius),
                    nameof(SharpenDetail),
                    nameof(SharpenMasking),
                    nameof(NoiseLuminance),
                    nameof(NoiseColor),
                    nameof(NoiseLuminanceDetail),
                    nameof(NoiseLuminanceContrast),
                    nameof(NoiseColorDetail),
                    nameof(NoiseColorSmoothness),
                    nameof(SelectedCameraProfile),
                    nameof(CurveHighlights),
                    nameof(CurveLights),
                    nameof(CurveDarks),
                    nameof(CurveShadows),
                    nameof(ShadowSplit),
                    nameof(MidtoneSplit),
                    nameof(HighlightSplit),
                    nameof(Curves),
                    HslPropertyName,
                    SectionsPropertyName,
                    nameof(VignetteAmount),
                    nameof(VignetteMidpoint),
                    nameof(VignetteRoundness),
                    nameof(VignetteFeather),
                    nameof(VignetteHighlights),
                    nameof(Crop),
                    nameof(CropAngle),
                    nameof(CropMode),
                    nameof(CropRatio),
                ]
        )
            Raise(name);
    }

    private static double ClampTone(double value) => Math.Clamp(value, -ToneExtent, ToneExtent);

    /// <summary>
    /// Forces <see cref="WhiteBalanceMode.Custom"/>, SEEDED FROM WHAT THE BOXES SHOW -- the camera's
    /// reading at As-Shot, or the preset's numbers. Without the seed the first touch would jump from
    /// the camera's balance to whatever 6500 K means for that sensor.
    /// </summary>
    private void ApplyWhiteBalance(
        Func<WhiteBalanceSettings, WhiteBalanceSettings> change,
        [CallerMemberName] string? name = null
    ) =>
        Apply(
            _current with
            {
                WhiteBalance = change(_current.WhiteBalance with { TemperatureK = TemperatureK, Tint = Tint }) with
                {
                    Mode = WhiteBalanceMode.Custom,
                },
            },
            name
        );

    private void ApplyTone(Func<ToneSettings, ToneSettings> change, [CallerMemberName] string? name = null) =>
        Apply(_current with { Tone = change(_current.Tone) }, name);

    private void ApplyPresence(Func<PresenceSettings, PresenceSettings> change, [CallerMemberName] string? name = null) =>
        Apply(_current with { Presence = change(_current.Presence) }, name);

    private void ApplySharpening(Func<SharpeningSettings, SharpeningSettings> change, [CallerMemberName] string? name = null) =>
        Apply(_current with { Detail = _current.Detail with { Sharpening = change(_current.Detail.Sharpening) } }, name);

    private void ApplyNoiseReduction(
        Func<NoiseReductionSettings, NoiseReductionSettings> change,
        [CallerMemberName] string? name = null
    ) => Apply(_current with { Detail = _current.Detail with { NoiseReduction = change(_current.Detail.NoiseReduction) } }, name);

    private void ApplyToneCurve(Func<ToneCurveSettings, ToneCurveSettings> change, [CallerMemberName] string? name = null) =>
        Apply(_current with { ToneCurve = change(_current.ToneCurve) }, name);

    private void LoadCurves()
    {
        var t = _current.ToneCurve;
        Curves.LoadFrom(
            new CurvesParameters(ToDefinition(t.Composite), ToDefinition(t.Red), ToDefinition(t.Green), ToDefinition(t.Blue))
        );
    }

    private static CurveDefinition? ToDefinition(DevelopCurve? curve) => curve is null ? null : new CurveDefinition(curve.Points);

    private static DevelopCurve? ToDevelop(CurveModel model) =>
        model.IsIdentity ? null : new DevelopCurve([.. model.Points.Select(p => p.Position)]);

    private void Apply(DevelopParameters next, string? name)
    {
        if (Post(next))
            Raise(name);
    }

    /// <summary>
    /// Fire-and-forget on purpose: the setters are property setters a slider writes on the UI thread,
    /// and <see cref="IDocumentDevelopPort.UpdateAsync"/> hands the revision to the engine mailbox
    /// rather than waiting on a frame. Returns false when the record did not actually change, so a
    /// clamped slider held past its end does not post the same value over and over.
    /// </summary>
    private bool Post(DevelopParameters next)
    {
        if (next == _current)
            return false;
        OpenGesture();
        _current = next;
        // Still fire-and-forget: this is a property setter on the UI thread and must not wait on a
        // frame. Only the FAULT is routed -- the engine mailbox is what makes waiting unnecessary,
        // and silence is what made a failed preview indistinguishable from a slider that did nothing.
        var update = _port.UpdateAsync(next);
        if (_onFault is { } onFault)
            _ = update.ContinueWith(
                t =>
                {
                    // Guarded rather than relying on OnlyOnFaulted alone: correctness must not depend
                    // on a flag one `|` away from being dropped in a future edit. Without this, losing
                    // OnlyOnFaulted would make a SUCCESSFUL update throw a NullReferenceException here
                    // -- t.Exception is null on success, and `!` does not check that -- and that NRE
                    // would become the fault of this discarded continuation task, observed by nobody.
                    // That is the exact silent-failure class this method exists to fix, one level down.
                    if (t.Exception is { } ex)
                        onFault(ex.GetBaseException());
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        return true;
    }
}
