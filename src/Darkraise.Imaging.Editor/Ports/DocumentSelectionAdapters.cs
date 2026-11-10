using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps the engine's selection commands. The one place a selection fault becomes a message the status
/// bar can show.
/// </summary>
public sealed class DocumentSelectionPort(Document document) : IDocumentSelectionPort
{
    private readonly Document _document = document ?? throw new ArgumentNullException(nameof(document));

    public bool HasSelection => _document.CurrentRevision.Selection.Active.IsActive;

    public RectI? SelectionBounds
    {
        get
        {
            var active = _document.CurrentRevision.Selection.Active;
            return active.IsActive ? active.Bounds : null;
        }
    }

    public bool IsQuickMask => _document.CurrentRevision.Selection.QuickMask is not null;

    // Quick Mask reports its own wording for a refusal with no message of its own; everything else goes through
    // RunAsync below.
    public async Task<SelectionResult> EnterQuickMaskAsync(ColorRgba overlayColor, float overlayOpacity) =>
        Report(await _document.ExecuteAsync(new EnterQuickMaskCommand(overlayColor, overlayOpacity)));

    public async Task<SelectionResult> ExitQuickMaskAsync() => Report(await _document.ExecuteAsync(new ExitQuickMaskCommand()));

    private static SelectionResult Report(CommandResult result) =>
        result.Succeeded
            ? SelectionResult.Ok()
            : SelectionResult.Refused(result.Failure?.Message ?? "Quick Mask could not be changed.");

    public Task<SelectionResult> SetShapeAsync(SelectionShapeSpec shape, SelectionCombineMode mode)
    {
        ArgumentNullException.ThrowIfNull(shape);
        return RunAsync(new SetSelectionShapeCommand(ToEngineShape(shape), mode));
    }

    public Task<SelectionResult> WandAsync(PointD documentPoint, WandSpec spec, SelectionCombineMode mode)
    {
        ArgumentNullException.ThrowIfNull(spec);
        // WandSelectCommand's own constructor throws when this pair is inconsistent; refusing here
        // keeps the ArgumentException off the UI thread's call stack and gives a reason a person can act on.
        if (!spec.SampleAllLayers && spec.TargetLayer is null)
            return Task.FromResult(SelectionResult.Refused("Select a layer, or turn on Sample All Layers."));

        var seed = new PointI((int)Math.Floor(documentPoint.X), (int)Math.Floor(documentPoint.Y));
        return RunAsync(
            new WandSelectCommand(
                seed,
                (byte)Math.Clamp(spec.Tolerance, 0, 255),
                spec.Contiguous,
                spec.SampleAllLayers,
                antiAlias: true,
                mode,
                spec.TargetLayer
            )
        );
    }

    public Task<SelectionResult> SelectAllAsync() => RunAsync(new SelectAllCommand());

    public Task<SelectionResult> DeselectAsync() => RunAsync(new DeselectCommand());

    public Task<SelectionResult> ReselectAsync() => RunAsync(new ReselectCommand());

    public Task<SelectionResult> InvertAsync() => RunAsync(new InvertSelectionCommand());

    private static SelectionShape ToEngineShape(SelectionShapeSpec spec)
    {
        if (spec.Rect is { } rect)
            return spec.CornerRadius > 0 ? new RoundedRectangleShape(rect, spec.CornerRadius) : new RectangleShape(rect);
        if (spec.EllipseBounds is { } bounds)
            return new EllipseShape(bounds);
        return new PolygonShape(spec.Points);
    }

    /// <summary>
    /// Every command's validation lives in its Apply, which runs on the write queue, so the fault
    /// arrives on the awaited task rather than at the call. The catches name the types rather than their
    /// ImagingException base for the reason DocumentPaintAdapters.cs:34-38 records: an unrelated
    /// engine fault must propagate instead of being downgraded to a dismissable status-bar refusal.
    /// </summary>
    private async Task<SelectionResult> RunAsync(DocumentCommand command)
    {
        try
        {
            var result = await _document.ExecuteAsync(command);
            return result.Succeeded
                ? SelectionResult.Ok()
                : SelectionResult.Refused(result.Failure?.Message ?? "The selection could not be changed.");
        }
        catch (InvalidSelectionOperationException ex)
        {
            return SelectionResult.Refused(ex.Message);
        }
        catch (InvalidLayerOperationException ex)
        {
            return SelectionResult.Refused(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return SelectionResult.Refused(ex.Message);
        }
    }
}
