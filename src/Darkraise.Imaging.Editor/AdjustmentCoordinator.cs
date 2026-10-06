using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// Owns creating adjustment layers: the nine command registrations, the placement rule, and the
/// select-what-you-just-made follow-through. The Adjustments panel invokes the same command ids, so there
/// is one registration point and no second copy of this logic to drift from it.
/// </summary>
public sealed class AdjustmentCoordinator(
    ILayerEditPort edit,
    Func<LayerId?> selectedLayer,
    Action<LayerId> select
)
{
    public static CommandId CommandFor(AdjustmentKind kind) =>
        kind switch
        {
            AdjustmentKind.Curves => CommandId.NewAdjustmentCurves,
            AdjustmentKind.Levels => CommandId.NewAdjustmentLevels,
            AdjustmentKind.HueSaturation => CommandId.NewAdjustmentHueSaturation,
            AdjustmentKind.BrightnessContrast => CommandId.NewAdjustmentBrightnessContrast,
            AdjustmentKind.Exposure => CommandId.NewAdjustmentExposure,
            AdjustmentKind.Vibrance => CommandId.NewAdjustmentVibrance,
            AdjustmentKind.ColorBalance => CommandId.NewAdjustmentColorBalance,
            AdjustmentKind.BlackAndWhite => CommandId.NewAdjustmentBlackAndWhite,
            AdjustmentKind.Invert => CommandId.NewAdjustmentInvert,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a tier-1 kind."),
        };

    public void Register(CommandDispatcher dispatcher)
    {
        foreach (var kind in AdjustmentDefaults.Tier1)
            dispatcher.Register(CommandFor(kind), () => CreateAsync(kind));
    }

    public async Task CreateAsync(AdjustmentKind kind, CancellationToken ct = default)
    {
        // Above the selection, because an adjustment affects what is BELOW it: created underneath the
        // layer a person just clicked, it would leave that layer untouched, which reads as the adjustment
        // not working rather than as a placement choice.
        var at = selectedLayer() is { } anchor
            ? new LayerInsertion(anchor, InsertRelation.Above)
            : LayerInsertion.AboveTop;

        var command = new AddAdjustmentLayerCommand(
            AdjustmentDefaults.NameFor(kind),
            kind,
            AdjustmentDefaults.For(kind),
            at
        );

        var result = await edit.ExecuteAsync(command, ct).ConfigureAwait(true);
        if (!result.Succeeded)
            return;

        // Creating an adjustment and being able to adjust it is one gesture, not two: the Properties
        // panel follows the selection, so selecting the new layer is what opens its editor.
        select(command.CreatedId);
    }
}
