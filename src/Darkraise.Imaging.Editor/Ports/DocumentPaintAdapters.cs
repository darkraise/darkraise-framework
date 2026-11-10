using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections.Commands;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps the engine's interactive stroke session. The one place a paint validation failure becomes a
/// message: BrushStrokeHandler.Create throws on a locked or non-raster target BEFORE pinning a
/// baseline, so catching here leaves the document untouched.
/// </summary>
public sealed class DocumentPaintPort(Document document) : IDocumentPaintPort
{
    private readonly Document _document = document ?? throw new ArgumentNullException(nameof(document));

    public StrokeStart BeginStroke(StrokeSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var descriptor = new BrushStrokeDescriptor
        {
            Tool = spec.Tool,
            Brush = spec.Brush,
            Target = new PaintTarget(spec.TargetLayer, spec.Target),
            Foreground = spec.Foreground,
            Background = spec.Background,
            CloneOptions = spec.CloneOptions,
        };

        try
        {
            return StrokeStart.Started(new StrokeHandle(_document.BeginBrushStroke(descriptor)));
        }
        // BrushStrokeHandler.Create rejects a locked target (LayerLockedException) or an unknown/
        // non-raster target (InvalidLayerOperationException); neither is InvalidOperationException.
        // Named explicitly rather than caught via their ImagingException base, so an unrelated
        // engine fault (ScratchStorageException, GpuUnavailableException, a future DocumentLimitException)
        // still propagates instead of being downgraded to a dismissable status-bar refusal.
        catch (LayerLockedException ex)
        {
            return StrokeStart.Refused(ex.Message);
        }
        catch (InvalidLayerOperationException ex)
        {
            return StrokeStart.Refused(ex.Message);
        }
        // Undo can turn Quick Mask off between the brush reading the mode and the engine pinning its
        // baseline, so a selection-mask stroke can meet NotInQuickMask here.
        catch (InvalidSelectionOperationException ex)
        {
            return StrokeStart.Refused(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return StrokeStart.Refused(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return StrokeStart.Refused(ex.Message);
        }
        catch (DocumentReadOnlyException ex)
        {
            return StrokeStart.Refused(ex.Reason);
        }
    }

    public ColorRgba? SampleColor(PointD documentPoint)
    {
        using var pin = _document.PinForComposite();
        return ColorSampler.Sample(
            pin.Revision,
            pin.Stamp,
            _document.Composite,
            documentPoint,
            SampleScope.Composite,
            SampleAverage.Point
        );
    }

    private sealed class StrokeHandle(IInteractiveSession session) : IStrokeHandle
    {
        private readonly IInteractiveSession _session = session;
        private bool _closed;

        public void Extend(PointD documentPoint)
        {
            if (_closed)
                return;
            _session.Update(InteractiveInput.Stroke(new StrokePoint(documentPoint, 1f, PointerKind.Mouse, 0)));
        }

        public async Task CommitAsync(CancellationToken ct = default)
        {
            if (_closed)
                return;
            _closed = true;
            await _session.CommitAsync(ct);
        }

        public void Cancel()
        {
            if (_closed)
                return;
            _closed = true;
            _session.Cancel();
        }

        public void Dispose()
        {
            Cancel();
            _session.Dispose();
        }
    }
}
