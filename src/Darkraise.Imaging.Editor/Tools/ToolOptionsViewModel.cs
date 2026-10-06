using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// One options strip per tool (doc 12 §Options bar, FR-UI-04). Load hydrates from the persisted
/// settings graph; Persist writes back through the host's settings store.
/// </summary>
public abstract class ToolOptionsViewModel : ObservableObject
{
    public abstract void Load(ToolOptionsSettings settings);

    public abstract void Persist(IEditorSettingsStore prefs);
}

/// <summary>
/// ToolManager builds one of these per tool rather than sharing an instance (its own comment explains
/// why), and Brush and Eraser both use this class. <paramref name="toolId"/> is the SAME value the
/// caller's own <c>ToolId</c> switch already selected on — not a second flag alongside it — so there is
/// only one place that says which tool this is, and Load/Persist read and write that tool's own slot
/// rather than risking a collision with a value that could silently drift out of step with it.
/// </summary>
public class BrushOptionsViewModel(ToolId toolId = ToolId.Brush) : ToolOptionsViewModel
{
    public const double MinSize = 1.0;
    public const double MaxSize = 5000.0;

    private double _size = 20,
        _hardness = 1,
        _opacity = 1,
        _flow = 1;

    public double Size
    {
        get => _size;
        set => Set(ref _size, Math.Clamp(value, MinSize, MaxSize));
    }

    public double Hardness
    {
        get => _hardness;
        set => Set(ref _hardness, Math.Clamp(value, 0.0, 1.0));
    }

    /// <summary>
    /// False for the pencil, which has no soft edge to soften. <c>PencilApplier</c> stamps through
    /// <c>TipStamp.Run(antiAliased: false)</c>, taking <c>DabTip.Threshold</c> — a branch that never
    /// reads <c>TipHardness</c> at all. The options bar asks this rather than switching on the tool id
    /// itself, so the knowledge stays with the type that knows why.
    /// </summary>
    public bool SupportsHardness => toolId != ToolId.Pencil;

    /// <summary>
    /// False for spot heal and the healing brush. Spot heal always replaces the healed area whole and takes
    /// no opacity or flow; the healing brush, like Photoshop's, always paints at full strength because the
    /// heal matches light, not coverage. Sliders for either would move and change nothing.
    /// </summary>
    public bool SupportsOpacityAndFlow => toolId is not (ToolId.SpotHeal or ToolId.HealingBrush);

    public double Opacity
    {
        get => _opacity;
        set => Set(ref _opacity, Math.Clamp(value, 0.0, 1.0));
    }

    public double Flow
    {
        get => _flow;
        set => Set(ref _flow, Math.Clamp(value, 0.0, 1.0));
    }

    public override void Load(ToolOptionsSettings settings)
    {
        var saved = SlotOf(settings);
        // Assign through the properties so bindings refresh and clamping applies.
        Size = saved.Size;
        Hardness = saved.Hardness;
        Opacity = saved.Opacity;
        Flow = saved.Flow;
    }

    public override void Persist(IEditorSettingsStore prefs) =>
        prefs.Update(s => s with { ToolOptions = WithSlot(s.ToolOptions) });

    // A switch, not a two-way ternary: a ToolId this view-model was never meant to represent throws
    // here rather than silently aliasing onto Brush, so a copy-pasted third brush-family case that
    // forgets to add its own slot fails loudly instead of quietly sharing the brush's.
    private BrushOptions SlotOf(ToolOptionsSettings settings) =>
        toolId switch
        {
            ToolId.Brush => settings.Brush,
            ToolId.Pencil => settings.Pencil,
            ToolId.Clone => settings.CloneStamp.Brush,
            ToolId.Eraser => settings.Eraser,
            ToolId.SpotHeal => settings.SpotHeal.Brush,
            ToolId.HealingBrush => settings.HealingBrush.Brush,
            _ => throw Unsupported(),
        };

    private ToolOptionsSettings WithSlot(ToolOptionsSettings toolOptions)
    {
        var current = new BrushOptions(Size, Hardness, Opacity, Flow);
        return toolId switch
        {
            ToolId.Brush => toolOptions with { Brush = current },
            ToolId.Pencil => toolOptions with { Pencil = current },
            ToolId.Clone => toolOptions with
            {
                CloneStamp = toolOptions.CloneStamp with { Brush = current },
            },
            ToolId.Eraser => toolOptions with { Eraser = current },
            ToolId.SpotHeal => toolOptions with
            {
                SpotHeal = toolOptions.SpotHeal with { Brush = current },
            },
            ToolId.HealingBrush => toolOptions with
            {
                HealingBrush = toolOptions.HealingBrush with { Brush = current },
            },
            _ => throw Unsupported(),
        };
    }

    private InvalidOperationException Unsupported() =>
        new($"BrushOptionsViewModel has no persisted slot for {nameof(ToolId)}.{toolId}.");

    /// <summary>
    /// The engine's view of these four fields. Lives here rather than in a controller because two
    /// controllers now build it — the brush family and the clone stamp — and a second copy of the
    /// float casts is a place for them to disagree.
    /// </summary>
    public BrushParameters ToBrushParameters() =>
        new()
        {
            DiameterPx = Size,
            Hardness = (float)Hardness,
            Opacity = SupportsOpacityAndFlow ? (float)Opacity : 1f,
            Flow = SupportsOpacityAndFlow ? (float)Flow : 1f,
        };

    /// <summary>
    /// Photoshop's bracket keys step by a proportion rather than a constant, so one press is a
    /// meaningful change at both a 3px and a 300px brush.
    /// </summary>
    public void StepSize(int direction)
    {
        // Math.Max on both branches would let Size - 1 always beat Size * 0.8 once Size > 5, so shrinking
        // needs Math.Min: the branch that keeps the value low, not the one that keeps it high.
        Size = direction > 0 ? Math.Max(Size * 1.25, Size + 1) : Math.Min(Size / 1.25, Size - 1);
    }
}

public sealed class WandOptionsViewModel : ToolOptionsViewModel
{
    public const int MinTolerance = 0;
    public const int MaxTolerance = 255;

    private int _tolerance = 32;
    private bool _contiguous = true;
    private bool _sampleAllLayers;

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

    /// <summary>
    /// FR-SEL-03's third parameter: sample the composite rather than the selected layer.
    /// WandSelectCommand requires a target layer whenever this is off, which the port enforces.
    /// </summary>
    public bool SampleAllLayers
    {
        get => _sampleAllLayers;
        set => Set(ref _sampleAllLayers, value);
    }

    public override void Load(ToolOptionsSettings settings)
    {
        Tolerance = settings.Wand.Tolerance;
        Contiguous = settings.Wand.Contiguous;
        SampleAllLayers = settings.Wand.SampleAllLayers;
    }

    public override void Persist(IEditorSettingsStore prefs) =>
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    Wand = new WandOptions(Tolerance, Contiguous, SampleAllLayers),
                },
            }
        );
}

/// <summary>
/// Move tool's options strip (FR-XFRM-09, doc 12 §Options bar): the auto-select-topmost toggle, off by
/// default so an existing selection survives a click until the person opts in.
/// </summary>
public sealed class MoveOptionsViewModel : ToolOptionsViewModel
{
    private bool _autoSelect;

    public bool AutoSelect
    {
        get => _autoSelect;
        set => Set(ref _autoSelect, value);
    }

    public override void Load(ToolOptionsSettings settings) =>
        AutoSelect = settings.Move.AutoSelect;

    public override void Persist(IEditorSettingsStore prefs) =>
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with { Move = new MoveOptions(AutoSelect) },
            }
        );
}

/// <summary>
/// FR-TOOL-07's clone stamp and FR-TOOL-09's healing brush, one instance per tool. Derives from <see cref="BrushOptionsViewModel"/> rather than repeating its
/// four fields, which buys more than brevity: the options bar builds its slider strip by matching
/// <c>is BrushOptionsViewModel</c>, and <c>ToolManager.StepActiveBrush</c> matches the same way, so the
/// clone stamp inherits the whole strip AND the bracket keys resize it — which is what Photoshop does.
/// </summary>
public sealed class CloneOptionsViewModel(ToolId toolId = ToolId.Clone)
    : BrushOptionsViewModel(toolId)
{
    private readonly bool _healing = toolId switch
    {
        ToolId.Clone => false,
        ToolId.HealingBrush => true,
        _ => throw new ArgumentOutOfRangeException(nameof(toolId), toolId, "Only source tools."),
    };
    private bool _aligned = true;
    private bool _sampleAllLayers;

    /// <summary>
    /// On by default, matching Photoshop: the source keeps its offset from one stroke to the next, so a
    /// retouch made of several short strokes stays continuous instead of restarting at the pin.
    /// </summary>
    public bool Aligned
    {
        get => _aligned;
        set => Set(ref _aligned, value);
    }

    /// <summary>Sample the composite rather than the target layer, which is how a clone lands on an
    /// otherwise empty retouch layer (FR-TOOL-07's third acceptance clause).</summary>
    public bool SampleAllLayers
    {
        get => _sampleAllLayers;
        set => Set(ref _sampleAllLayers, value);
    }

    public override void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        base.Load(settings); // the brush half, through this tool's own slot
        var slot = _healing ? settings.HealingBrush : settings.CloneStamp;
        Aligned = slot.Aligned;
        SampleAllLayers = slot.SampleAllLayers;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        base.Persist(prefs);
        prefs.Update(s =>
            s with
            {
                ToolOptions = _healing
                    ? s.ToolOptions with
                    {
                        HealingBrush = s.ToolOptions.HealingBrush with
                        {
                            Aligned = Aligned,
                            SampleAllLayers = SampleAllLayers,
                        },
                    }
                    : s.ToolOptions with
                    {
                        CloneStamp = s.ToolOptions.CloneStamp with
                        {
                            Aligned = Aligned,
                            SampleAllLayers = SampleAllLayers,
                        },
                    },
            }
        );
    }
}

/// <summary>
/// FR-TOOL-08's spot heal. Derives from <see cref="BrushOptionsViewModel"/> for the reason
/// <see cref="CloneOptionsViewModel"/> does: the Size slider and the bracket keys come with it.
/// </summary>
public sealed class SpotHealOptionsViewModel() : BrushOptionsViewModel(ToolId.SpotHeal)
{
    private bool _sampleAllLayers;

    /// <summary>Sample the composite rather than the target layer, which is how a heal lands on an
    /// otherwise empty retouch layer.</summary>
    public bool SampleAllLayers
    {
        get => _sampleAllLayers;
        set => Set(ref _sampleAllLayers, value);
    }

    public override void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        base.Load(settings);
        SampleAllLayers = settings.SpotHeal.SampleAllLayers;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        base.Persist(prefs);
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    SpotHeal = s.ToolOptions.SpotHeal with { SampleAllLayers = SampleAllLayers },
                },
            }
        );
    }
}
