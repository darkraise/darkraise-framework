using Darkraise.Imaging.Editor;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The paint bucket's options strip (FR-TOOL-06). Every value here is a parameter <c>RegionGrow</c> or
/// <c>RasterFill</c> already takes, so the strip is a view over the command rather than a second model
/// of it.
/// </summary>
public sealed class BucketOptionsViewModel : ToolOptionsViewModel
{
    public const int MinTolerance = 0;
    public const int MaxTolerance = 255;

    private int _tolerance = 32;
    private bool _contiguous = true;
    private bool _antiAlias = true;
    private bool _sampleAllLayers;
    private double _opacity = 1.0;

    /// <summary>
    /// On the 0..255 scale a person sees, matching the magic wand's own strip. The command converts it
    /// to the document's depth, so nothing on this side knows whether the picture is 8- or 16-bit.
    /// </summary>
    public int Tolerance
    {
        get => _tolerance;
        set => Set(ref _tolerance, Math.Clamp(value, MinTolerance, MaxTolerance));
    }

    public bool Contiguous
    {
        get => _contiguous;
        set => Set(ref _contiguous, value);
    }

    public bool AntiAlias
    {
        get => _antiAlias;
        set => Set(ref _antiAlias, value);
    }

    public bool SampleAllLayers
    {
        get => _sampleAllLayers;
        set => Set(ref _sampleAllLayers, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => Set(ref _opacity, Math.Clamp(value, 0.0, 1.0));
    }

    public override void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var stored = settings.Bucket;
        Tolerance = stored.Tolerance;
        Contiguous = stored.Contiguous;
        AntiAlias = stored.AntiAlias;
        SampleAllLayers = stored.SampleAllLayers;
        Opacity = stored.Opacity;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    Bucket = new BucketOptions(
                        Tolerance,
                        Contiguous,
                        AntiAlias,
                        SampleAllLayers,
                        Opacity
                    ),
                },
            }
        );
    }
}
