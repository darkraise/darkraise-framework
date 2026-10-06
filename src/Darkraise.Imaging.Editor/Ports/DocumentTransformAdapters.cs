using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps the engine's move and free-transform sessions. The one place a move or transform validation
/// failure becomes a message the status bar can show.
/// </summary>
public sealed class DocumentTransformPort(Document document) : IDocumentTransformPort
{
    private readonly Document _document =
        document ?? throw new ArgumentNullException(nameof(document));

    public GestureStart BeginMove(MoveSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var descriptor = new MoveDescriptor
        {
            Targets = [spec.Target],
            DuplicateFirst = spec.DuplicateFirst,
            FloatSelectionContents = spec.FloatSelectionContents,
        };
        return Begin(() => _document.BeginMove(descriptor));
    }

    public GestureStart BeginTransform(TransformSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var descriptor = new TransformDescriptor
        {
            Target = TargetOf(spec),
            Kind = spec.StartAsPerspective ? TransformKind.Homography : TransformKind.Affine,
            PreviewLevelHint = spec.PreviewLevel,
        };
        ITransformSession? session = null;
        var start = Begin(() => session = _document.BeginTransform(descriptor));
        return start.Handle is { } handle
            ? GestureStart.Started(handle, session!.SupportsPerspective)
            : start;
    }

    public bool SupportsPerspective(TransformSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return _document.SupportsPerspective(TargetOf(spec));
    }

    private static TransformTarget TargetOf(TransformSpec spec) =>
        spec.SelectionPixels
            ? TransformTarget.SelectionPixels(spec.Target)
            : TransformTarget.Layers([spec.Target]);

    public RectD? TransformSourceBounds(TransformSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var revision = _document.CurrentRevision;
        if (spec.SelectionPixels)
        {
            var active = revision.Selection.Active;
            if (!active.IsActive)
                return null;
            var b = active.Bounds;
            return new RectD(b.X, b.Y, b.Width, b.Height);
        }

        if (revision.FindLayer(spec.Target) is null)
            return null;
        // The same call TransformHandler.Create makes for a layer target, so the handles are drawn
        // around exactly what the gesture will act on rather than around an approximation of it.
        var bounds = TransformGeometry.GetContentBounds(
            revision,
            ImmutableArray.Create(spec.Target)
        );
        return bounds.Width <= 0 || bounds.Height <= 0 ? null : bounds;
    }

    // Safe without a Pin(): HistoryLog.Record TryRetains every committed revision, so a bare
    // CurrentRevision read here always lands on a revision the history log itself still holds — the
    // same anchor TransformSourceBounds' own bare read above relies on.
    public LayerId? HitTestTopmost(PointD documentPoint) =>
        LayerHitTest.TopmostAt(_document.CurrentRevision, documentPoint);

    /// <summary>
    /// Both handlers validate on THIS thread, before the session pins a baseline or lifts a float, so a
    /// refusal here leaves the document untouched. The catches name the types rather than their
    /// ImagingException base, for the reason DocumentPaintAdapters.cs:34-38 records.
    ///
    /// <para>
    /// <see cref="InvalidOperationException"/> is caught too, and it is not a catch-all: Document's
    /// generic BeginInteractive guards with a CAS and throws exactly that when a session is already live
    /// (Documents/Document.cs:205). A brush stroke, a move and a transform all pass through it, so
    /// "start a move while a transform is open" is a real collision — and a refusal a person can read is
    /// the right answer to it, not a crash.
    /// </para>
    /// </summary>
    private static GestureStart Begin(Func<IInteractiveSession> begin)
    {
        try
        {
            return GestureStart.Started(new GestureHandle(begin()));
        }
        catch (LayerLockedException ex)
        {
            return GestureStart.Refused(ex.Message);
        }
        catch (InvalidLayerOperationException ex)
        {
            return GestureStart.Refused(ex.Message);
        }
        catch (InvalidTransformException ex)
        {
            return GestureStart.Refused(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return GestureStart.Refused(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return GestureStart.Refused(ex.Message);
        }
    }

    private sealed class GestureHandle(IInteractiveSession session) : IGestureHandle
    {
        private readonly IInteractiveSession _session = session;
        private bool _closed;

        public void UpdateDelta(PointI delta)
        {
            if (!_closed)
                _session.Update(InteractiveInput.MoveDelta(delta));
        }

        public void UpdateMatrix(in Matrix3x2D matrix)
        {
            if (!_closed)
                _session.Update(InteractiveInput.AffineMatrix(matrix));
        }

        public void UpdateCorners(in QuadD corners)
        {
            if (!_closed)
                _session.Update(InteractiveInput.HomographyCorners(corners));
        }

        public Task<CommandResult> CommitAsync(CancellationToken ct = default)
        {
            if (_closed)
                return Task.FromResult(
                    CommandResult.Fail(
                        new CommandFailure("closed", "The gesture has already ended.")
                    )
                );
            _closed = true;
            return _session.CommitAsync(ct);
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
