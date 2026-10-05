using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Selections;

// doc 08 §Transform selection (FR-XFRM-10). Only Affine is realized here. TransformModel now HAS a
// Perspective case (X9), and the resampler can distort a mask through a homography, but wiring the
// perspective handles/preview into the selection-transform gesture is a separate follow-up (S7); until
// then Homography is rejected at Begin rather than left to fail deep inside the gesture machinery.
public enum SelectionTransformKind : byte
{
    Affine,
    Homography,
}

// Standalone sealed record rather than a subtype of InteractiveDescriptor: that type is a readonly
// record struct, and a struct cannot be a base type (the same constraint MoveDescriptor, X7, hit).
public sealed record TransformSelectionDescriptor(SelectionTransformKind Kind);

public interface ITransformSelectionSession : IInteractiveSession
{
    // Sets the CURRENT gesture matrix (document space, source = the selection at Begin). Latest-wins:
    // each call replaces the prior matrix outright, never composes. A singular matrix is dropped
    // silently (doc 08/X8 convention: a preview update must never throw mid-gesture).
    void SetMatrix(in Matrix3x2D m);
}

// The transform-selection gesture as a self-contained, non-generic IInteractiveSession (mirrors X7's
// MoveSession rather than the fictional ctx.PublishOutline / IInteractiveHandler.Commit(revision-return)
// sketch — neither exists). Unlike Move, a transform-selection preview touches no pixels and publishes
// no interim revision: SetMatrix only re-derives the marching-ants preview by transforming the outline
// polylines CACHED at Begin (cheap Vector2 point maps), so every Update is synchronous and there is no
// drain/mailbox machinery to speak of. The mask itself is resampled exactly once, at commit.
//
// Slot discipline (controller amendment): this session shares Document's single-slot interactive
// discipline (_interactiveActive/_interactiveBaseline, PreviewInteractiveAsync/CommitInteractiveAsync/
// RollbackInteractiveAsync) — the same slot MoveSession and the adjustment-scrub session use — rather
// than the brush stroke's independent per-session pin (InteractiveSession, Documents/InteractiveSession.
// cs, which never touches that slot). Transform-selection is, like Move, a single whole-gesture-in-one-
// revision tool built from a pinned baseline with cancel/commit republish semantics; that is exactly the
// shared slot's contract, and sharing it keeps a transform-selection gesture mutually exclusive with a
// concurrent Move or adjustment scrub on the same document (brush strokes are a different animal — a
// point-queue dab stream with no single "final delta" — which is presumably why they opted out).
internal sealed class TransformSelectionSession : ITransformSelectionSession
{
    private readonly Document _doc;
    private readonly ulong _baseVersion;
    private readonly ImmutableArray<SelectionPolyline> _baseOutline; // doc-space, cached at Begin
    private Matrix3x2D _matrix = Matrix3x2D.Identity;
    private SelectionOutline _previewOutline;
    private int _terminal;

    private TransformSelectionSession(
        Document doc,
        ulong baseVersion,
        ImmutableArray<SelectionPolyline> baseOutline
    )
    {
        _doc = doc;
        _baseVersion = baseVersion;
        _baseOutline = baseOutline;
        _previewOutline = new SelectionOutline(baseVersion, baseOutline, isTruncated: false);
    }

    // Begin-time validation (doc 08 §Error handling): an unsupported kind or no active selection faults
    // here, before Document pins anything, so BeginTransformSelection's catch unwinds the CAS/pin and
    // the document is immediately reusable.
    internal static TransformSelectionSession Create(
        Document doc,
        DocumentRevision baseline,
        TransformSelectionDescriptor descriptor
    )
    {
        if (descriptor.Kind == SelectionTransformKind.Homography)
            throw new NotSupportedException(
                "Homography selection transforms are a follow-up (S7): the TransformModel Perspective "
                    + "case exists (X9), but the perspective selection-transform gesture is not wired yet."
            );
        if (!baseline.Selection.Active.IsActive)
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.NoActiveSelection,
                "Transform selection requires an active selection."
            );

        var canvasRect = new RectI(0, 0, baseline.CanvasSize.Width, baseline.CanvasSize.Height);
        var outline = SelectionOutlineExtractor.Extract(baseline, canvasRect, level: 0);
        return new TransformSelectionSession(doc, outline.SelectionVersion, outline.Polylines);
    }

    // The live preview outline (S8 hook): Document.GetSelectionOutline returns this in place of the
    // cached extraction while this session is the document's active transform-selection gesture.
    // SelectionOutline is immutable, so a plain volatile-published reference is race-free to read from
    // whatever thread renders a frame.
    internal SelectionOutline PreviewOutline => Volatile.Read(ref _previewOutline);

    public void Update(in InteractiveInputValue input)
    {
        if (input.Parameters is Matrix3x2D m)
            SetMatrix(m);
    }

    public void SetMatrix(in Matrix3x2D m)
    {
        if (Volatile.Read(ref _terminal) != 0)
            return;
        // Matrix3x2D.Invert's own singularity floor (1e-12) — checked here, not caught as an exception,
        // so a degenerate in-flight matrix (e.g. a momentary zero-scale drag) never throws mid-gesture.
        if (Math.Abs(m.Determinant) < 1e-12)
            return;
        _matrix = m;
        Volatile.Write(ref _previewOutline, TransformOutline(m));
    }

    private SelectionOutline TransformOutline(in Matrix3x2D m)
    {
        var builder = ImmutableArray.CreateBuilder<SelectionPolyline>(_baseOutline.Length);
        foreach (var polyline in _baseOutline)
        {
            var src = polyline.Points.Span;
            var dst = new Vector2[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                var p = m.Transform(new PointD(src[i].X, src[i].Y));
                dst[i] = new Vector2((float)p.X, (float)p.Y);
            }
            builder.Add(new SelectionPolyline(dst, polyline.IsClosed));
        }
        return new SelectionOutline(_baseVersion, builder.MoveToImmutable(), isTruncated: false);
    }

    // Clears the S8 hook BEFORE awaiting the terminal fold, not after. The gesture is over the
    // instant Commit/Cancel is called, so the preview is invalid from that point regardless of how
    // many scheduler hops CommitInteractiveAsync/RollbackInteractiveAsync need before the
    // terminal/rolled-back revision actually publishes (TaskCompletionSource with
    // RunContinuationsAsynchronously means that publish is on a different thread hop than this
    // method's continuation — see task-S7-review.md Finding 1). Clearing here first means
    // GetSelectionOutline falls through to the S8 cache path for the whole commit/cancel window;
    // during that window it correctly reports whatever revision is current — the OLD pre-gesture
    // outline right up until the publish lands, never a phantom preview. That transient "shows the
    // old outline while the fold is in flight" behavior is intentional, not a bug: the pre-commit
    // revision genuinely IS still `doc.CurrentRevision` until the publish completes.
    public async Task<CommandResult> CommitAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            throw new InvalidOperationException(
                "the transform-selection session is already closed"
            );
        _doc.ClearActiveTransformSelection(this);
        return await _doc.CommitInteractiveAsync(new TransformSelectionCommitCommand(_matrix), ct)
            .ConfigureAwait(false);
    }

    public void Cancel() => CancelAsync().GetAwaiter().GetResult();

    private async Task CancelAsync()
    {
        if (Interlocked.Exchange(ref _terminal, 1) != 0)
            return;
        _doc.ClearActiveTransformSelection(this);
        await _doc.RollbackInteractiveAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _terminal) != 0)
            return;
        Cancel();
    }
}

// Folds the whole gesture into one revision: inverse-maps the Active mask through the final matrix
// ONCE (Alpha8 bilinear), clipped to the canvas. Reached only via CommitInteractiveAsync, whose republish
// of the pinned baseline makes ctx.Revision here exactly that baseline (mirrors MoveLayersCommand/
// FloatMoveCommand, X7). Re-validates NoActiveSelection defensively — the session already checked this
// at Begin, but a command must never trust a stale precondition from outside its own Apply.
internal sealed class TransformSelectionCommitCommand(Matrix3x2D matrix) : DocumentCommand
{
    public override string DisplayName => "Transform Selection";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var active = ctx.Revision.Selection.Active;
        if (!active.IsActive)
            throw new InvalidSelectionOperationException(
                SelectionErrorReason.NoActiveSelection,
                "Transform selection requires an active selection."
            );

        var canvasRect = new RectI(
            0,
            0,
            ctx.Revision.CanvasSize.Width,
            ctx.Revision.CanvasSize.Height
        );
        var moved = Resampler.Resample(
            active.Mask.Surface,
            TransformModel.Affine(matrix),
            ResampleFilter.Bilinear,
            canvasRect,
            ctx.Store,
            out var delta
        );
        ctx.RecordDelta(delta);
        ctx.MarkDirty(canvasRect);
        return ctx.With(selection: SelectionResult.From(ctx, MaskSurface.FromSurface(moved)));
    }
}
