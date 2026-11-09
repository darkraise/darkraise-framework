using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
// Aliased, not merely imported. There are TWO types named GradientSpec: this one, which the renderer
// consumes and which carries independent colour and alpha tracks, and Darkraise.Imaging.Documents'
// fill-layer type, which carries neither an alpha track nor a dither flag. Both namespaces are in scope
// here, so the compiler calls the bare name ambiguous — which is the lucky case. A file importing only
// one of them compiles silently against whichever is in scope.
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Adapts the engine's gradient session to <see cref="IDocumentGradientPort"/>, the way
/// <c>DocumentShapePort</c> adapts the shape sessions. Thin on purpose: there is no refusal to
/// translate, because a gradient names no target the way a shape re-entry does — the layer it fills is
/// the one the caller already had selected, and a bad target throws from the command rather than from
/// the session constructor.
/// </summary>
public sealed class DocumentGradientPort(Document document) : IDocumentGradientPort
{
    public IGradientHandle BeginGradient(
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity
    )
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new Handle(document.BeginGradient(target, spec, shape, reverse, dither, opacity));
    }

    public IGradientHandle BeginGradient(
        LayerId target,
        GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity,
        PaintTargetKind targetKind
    )
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new Handle(document.BeginGradient(target, spec, shape, reverse, dither, opacity, targetKind));
    }

    private sealed class Handle(IGradientSession session) : IGradientHandle
    {
        public Task DragToAsync(PointD startPoint, PointD endPoint, CancellationToken ct = default) =>
            session.DragToAsync(startPoint, endPoint, ct);

        public Task<CommandResult> CommitAsync(CancellationToken ct = default) => session.CommitAsync(ct);

        public void Cancel() => session.Cancel();

        public ValueTask DisposeAsync()
        {
            session.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
