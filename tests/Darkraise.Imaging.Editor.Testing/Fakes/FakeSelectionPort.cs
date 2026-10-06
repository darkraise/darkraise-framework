using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// Records what a controller or a command asked for, and can be told to refuse the next call. Mirrors
/// <see cref="RecordingPaintPort"/>'s shape so a reader who knows one knows the other.
/// </summary>
public sealed class FakeSelectionPort : IDocumentSelectionPort
{
    public List<(SelectionShapeSpec Shape, SelectionCombineMode Mode)> Shapes { get; } = [];
    public List<(PointD Point, WandSpec Spec, SelectionCombineMode Mode)> Wands { get; } = [];
    public List<string> Globals { get; } = [];

    /// <summary>Consumed by the next call, which refuses with it. One-shot, so a test says which call fails.</summary>
    public string? NextRefusal { get; set; }

    public bool HasSelection { get; set; }
    public RectI? SelectionBounds { get; set; }

    public bool IsQuickMask { get; set; }

    /// <summary>When set, a Quick Mask enter or exit does not finish until this completes, so a test can overlap two toggles.</summary>
    public Task? HoldQuickMask { get; set; }

    /// <summary>What the last <see cref="EnterQuickMaskAsync"/> asked for.</summary>
    public (ColorRgba Color, float Opacity)? LastOverlay { get; private set; }

    public Task<SelectionResult> EnterQuickMaskAsync(ColorRgba overlayColor, float overlayOpacity)
    {
        LastOverlay = (overlayColor, overlayOpacity);
        return Flip("EnterQuickMask", on: true);
    }

    public Task<SelectionResult> ExitQuickMaskAsync() => Flip("ExitQuickMask", on: false);

    private async Task<SelectionResult> Flip(string name, bool on)
    {
        if (HoldQuickMask is { } hold)
            await hold;
        var result = await Record(name);
        if (result.RefusalReason is null)
            IsQuickMask = on;
        return result;
    }

    public Task<SelectionResult> SetShapeAsync(SelectionShapeSpec shape, SelectionCombineMode mode)
    {
        Shapes.Add((shape, mode));
        return Result();
    }

    public Task<SelectionResult> WandAsync(
        PointD documentPoint,
        WandSpec spec,
        SelectionCombineMode mode
    )
    {
        Wands.Add((documentPoint, spec, mode));
        return Result();
    }

    public Task<SelectionResult> SelectAllAsync() => Record("SelectAll");

    public Task<SelectionResult> DeselectAsync() => Record("Deselect");

    public Task<SelectionResult> ReselectAsync() => Record("Reselect");

    public Task<SelectionResult> InvertAsync() => Record("Invert");

    private Task<SelectionResult> Record(string name)
    {
        Globals.Add(name);
        return Result();
    }

    private Task<SelectionResult> Result()
    {
        if (NextRefusal is not { } reason)
            return Task.FromResult(SelectionResult.Ok());
        NextRefusal = null;
        return Task.FromResult(SelectionResult.Refused(reason));
    }
}
