using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Dialogs;

/// <summary>Where <c>Edit ▸ Fill</c> takes its colour from.</summary>
public enum FillSource
{
    Foreground,
    Background,
    Custom,

    /// <summary>Synthesized from the surroundings (FR-TOOL-10) rather than a colour.</summary>
    ContentAware,
}

/// <summary>
/// What <c>Edit ▸ Fill…</c> is asking (FR-SEL-01). Separated from the dialog for the reason every
/// view-model in this application is: the resolution below — which of three sources a colour comes from,
/// and what command that becomes — is the part worth testing, and a dialog cannot be tested headlessly.
///
/// <para><b>No blend mode.</b> The fill composites Normal only; §2.2 of the design records why, and it
/// is a deliberate gap against Photoshop rather than an omission.</para>
/// </summary>
public sealed class FillViewModel : ObservableObject
{
    private FillSource _source = FillSource.Foreground;
    private ColorRgba _customColor = new(0, 0, 0, 255);
    private double _opacity = 1.0;
    private bool _sampleAllLayers;

    public FillSource Source
    {
        get => _source;
        set => Set(ref _source, value);
    }

    /// <summary>Only consulted when <see cref="Source"/> is <see cref="FillSource.Custom"/>.</summary>
    public ColorRgba CustomColor
    {
        get => _customColor;
        set => Set(ref _customColor, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => Set(ref _opacity, Math.Clamp(value, 0.0, 1.0));
    }

    /// <summary>
    /// Resolved against the LIVE tool colours rather than a copy taken when the dialog opened: a person
    /// can change the foreground from the colour panel while this is up, and the fill they then confirm
    /// should be the colour they can see.
    /// </summary>
    public ColorRgba ResolveColor(ToolColorState colors)
    {
        ArgumentNullException.ThrowIfNull(colors);
        return Source switch
        {
            FillSource.Background => colors.Background,
            FillSource.Custom => CustomColor,
            _ => colors.Foreground,
        };
    }

    /// <summary>Only consulted when <see cref="Source"/> is <see cref="FillSource.ContentAware"/>.</summary>
    public bool SampleAllLayers
    {
        get => _sampleAllLayers;
        set => Set(ref _sampleAllLayers, value);
    }

    public bool IsContentAware => Source == FillSource.ContentAware;

    public ContentAwareFillRequest BuildContentAwareRequest(LayerId target) => new(target, SampleAllLayers, (float)Opacity);

    public FillSelectionCommand BuildCommand(
        LayerId target,
        ToolColorState colors,
        PaintTargetKind kind = PaintTargetKind.LayerPixels
    ) => new(target, ResolveColor(colors), (float)Opacity, kind);
}
