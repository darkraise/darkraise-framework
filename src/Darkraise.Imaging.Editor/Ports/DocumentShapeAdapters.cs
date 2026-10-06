using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps the engine's shape create/edit sessions. <c>Document.BeginShapeCreate</c> and
/// <c>BeginShapeEdit</c> shipped with the vector stack and had no caller in <c>src/</c> at all until
/// the Shapes tool; this is that caller.
/// </summary>
public sealed class DocumentShapePort(Document document) : IDocumentShapePort
{
    public IShapeCreateHandle BeginCreate(ShapeCreateDescriptor descriptor, PointD anchor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return new CreateHandle(document.BeginShapeCreate(descriptor, anchor));
    }

    /// <summary>
    /// The engine reports each refusal as a distinct exception rather than a result, because
    /// <c>BeginShapeEdit</c> validates in its session constructor — which is also what unwinds the
    /// baseline pin. Translating here keeps that unwinding intact while giving the tool a value to
    /// branch on, so a double-click on the wrong layer is an answer rather than a thrown exception a
    /// controller has to catch.
    /// </summary>
    public ShapeEditStart BeginEdit(LayerId layer)
    {
        try
        {
            return ShapeEditStart.Started(new EditHandle(document.BeginShapeEdit(layer)));
        }
        catch (LayerLockedException)
        {
            return ShapeEditStart.Refused(ShapeEditRefusal.Locked);
        }
        catch (InvalidLayerOperationException ex)
            when (ex.Reason is LayerOperationError.NotAShape or LayerOperationError.UnknownLayer)
        {
            return ShapeEditStart.Refused(
                ex.Reason == LayerOperationError.NotAShape
                    ? ShapeEditRefusal.NotAShape
                    : ShapeEditRefusal.UnknownLayer
            );
        }
    }

    private sealed class CreateHandle(IShapeCreateSession session) : IShapeCreateHandle
    {
        public Task DragToAsync(
            PointD point,
            bool constrain,
            bool fromCentre,
            CancellationToken ct = default
        ) => session.DragToAsync(point, constrain, fromCentre, ct);

        public Task<CommandResult> CommitAsync(CancellationToken ct = default) =>
            session.CommitAsync(ct);

        public void Cancel() => session.Cancel();

        public ValueTask DisposeAsync()
        {
            session.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class EditHandle(IShapeEditSession session) : IShapeEditHandle
    {
        public ShapeContent Content => session.Content;

        public Task SetContentAsync(ShapeContent content, CancellationToken ct = default) =>
            session.SetContentAsync(content, ct);

        public Task SetCornerRadiusAsync(double radius, CancellationToken ct = default) =>
            session.SetCornerRadiusAsync(radius, ct);

        public Task<CommandResult> CommitAsync(CancellationToken ct = default) =>
            session.CommitAsync(ct);

        public void Cancel() => session.Cancel();

        public ValueTask DisposeAsync()
        {
            session.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
