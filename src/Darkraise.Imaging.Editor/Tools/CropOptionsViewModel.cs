using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Mvvm;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The crop tool's aspect-ratio presets. Original and Free both resolve to no fixed ratio — Original
/// because it tracks whatever ratio the open document already has, which only the crop tool controller
/// knows (see <see cref="CropOptionsViewModel.RatioFor"/>).
/// </summary>
public enum AspectPreset
{
    Original,
    Free,
    Square,
    FourFive,
    SixteenNine,
    Custom,

    // Appended, not inserted: the preset is stored by name, and its position orders nothing.
    ThreeTwo,
}

/// <summary>
/// Crop tool's options strip (doc 12 §Options bar, FR-UI-04): the aspect preset, the custom ratio
/// fields it falls back on, the straighten toggle and the delete-cropped-pixels toggle. The crop tool
/// controller reads this to constrain the crop rectangle and to decide what CropCommand does with the
/// pixels the frame excludes.
/// </summary>
public sealed class CropOptionsViewModel : ToolOptionsViewModel
{
    private AspectPreset _preset = AspectPreset.Free;
    private double _customWidth = 1.0;
    private double _customHeight = 1.0;

    // Owner ruling, not an implementation preference: cropping keeps the pixels outside the frame and
    // Reveal All brings them back, recoverable even after save and reopen. Do not default this to true.
    private bool _deleteCroppedPixels;
    private bool _straightenMode;

    public AspectPreset Preset
    {
        get => _preset;
        set => Set(ref _preset, value);
    }

    public double CustomWidth
    {
        get => _customWidth;
        set => Set(ref _customWidth, value);
    }

    public double CustomHeight
    {
        get => _customHeight;
        set => Set(ref _customHeight, value);
    }

    public bool DeleteCroppedPixels
    {
        get => _deleteCroppedPixels;
        set => Set(ref _deleteCroppedPixels, value);
    }

    public bool StraightenMode
    {
        get => _straightenMode;
        set => Set(ref _straightenMode, value);
    }

    private bool _portrait;

    /// <summary>Swap: the preset's ratio turned on its side.</summary>
    public bool Portrait
    {
        get => _portrait;
        set => Set(ref _portrait, value);
    }

    /// <summary>
    /// The fixed width/height ratio for <paramref name="preset"/>, or null when there isn't one.
    /// Original returns null on purpose: this view-model has no idea what document is open, so it
    /// cannot know the document's own ratio. The crop tool controller resolves Original against the
    /// active document instead — do not "fix" this to guess at a ratio here.
    /// </summary>
    public double? RatioFor(AspectPreset preset)
    {
        double? ratio =
            preset == AspectPreset.Custom
                ? CustomWidth > 0 && CustomHeight > 0
                    ? CustomWidth / CustomHeight
                    : null
                : CropAspects.FixedRatio(preset);
        return ratio is { } r && Portrait ? 1 / r : ratio;
    }

    public override void Load(ToolOptionsSettings settings)
    {
        var saved = settings.Crop;
        // Assign through the properties so bindings refresh.
        Preset = saved.Preset;
        CustomWidth = saved.CustomWidth;
        CustomHeight = saved.CustomHeight;
        DeleteCroppedPixels = saved.DeleteCroppedPixels;
        StraightenMode = saved.StraightenMode;
        Portrait = saved.Portrait;
    }

    public override void Persist(IEditorSettingsStore prefs) =>
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    Crop = new CropOptions(Preset, CustomWidth, CustomHeight, DeleteCroppedPixels, StraightenMode, Portrait),
                },
            }
        );
}
