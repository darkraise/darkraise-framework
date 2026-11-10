using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Everything the shell needs from one open engine document. Document is sealed with an internal
/// constructor (Documents/Document.cs:18,33) and the engine grants InternalsVisibleTo only to
/// Darkraise.Imaging.Tests, so no app test can build one. Every type named here — DocumentId, SizeI,
/// ViewportSpec — is constructible from Darkfoto.App.Tests, per the H2-01 port canon.
/// </summary>
public interface IDocumentSurface
{
    DocumentId Id { get; }

    SizeI CanvasSize { get; }

    /// <summary>The current revision's resolution, in pixels per inch (doc 08's Image Size dialog).</summary>
    double Ppi { get; }

    /// <summary>
    /// The current revision's guides (FR-UI-09), in DOCUMENT-space pixels. Undoable state like anything
    /// else on a revision, which is why it is read from here per use rather than mirrored app-side: a
    /// mirror would go stale on the first undo.
    /// </summary>
    ImmutableArray<Guide> Guides { get; }

    /// <summary>
    /// The current revision's slices, read per use like <see cref="Guides"/>; a mirror would go stale on undo.
    /// </summary>
    ImmutableArray<Slice> Slices { get; }

    /// <summary>The current revision's bit depth, for the status bar's document summary (D43).</summary>
    ColorDepth Depth { get; }

    /// <summary>The current revision's working profile, for the status bar's document summary (D43).</summary>
    ColorProfileId Profile { get; }

    /// <summary>Doc 11's saved-marker state, from HistoryLog.IsDirty (History/HistoryLog.cs:130).</summary>
    bool IsDirty { get; }

    /// <summary>
    /// The <c>sourceFingerprint</c> the .dfp this document was opened from carried (modder-adoption spec
    /// D-MA6), or null. File provenance, not document state: fixed at open, never undone. A host that
    /// keeps a flattened copy beside the .dfp compares it with that copy before trusting the layers.
    /// </summary>
    string? SourceFingerprint { get; }

    /// <summary>
    /// The engine document's read-only reason; non-null makes it read-only. Hosts set it through
    /// <see cref="Canvas.EditorDocument.ReadOnlyReason"/>. The default body keeps a surface with no engine
    /// document behind it always writable.
    /// </summary>
    string? ReadOnlyReason
    {
        get => null;
        set { }
    }

    /// <summary>
    /// Raised on an ENGINE thread whenever the history log moves (History/HistoryLog.cs:146).
    /// Subscribers must marshal to the UI thread before touching a control or a view-model.
    /// </summary>
    event Action? DirtyChanged;

    /// <summary>
    /// Raised on an ENGINE thread when the current revision's slices differ from the last raised, including
    /// through undo and redo. Subscribers marshal to the UI thread.
    /// </summary>
    event Action? SlicesChanged;

    /// <summary>
    /// The document's layer tree, already flattened into rows a panel can render. This and the two
    /// members below are the whole of the layer/history boundary: no engine LayerNode, Document or
    /// HistoryLog crosses into the shell, so the panels stay constructible from a test.
    /// </summary>
    ILayerTreeSource Layers { get; }

    /// <summary>
    /// Executes document commands and opens doc 11 history groups. The only write path the shell has
    /// into a document.
    /// </summary>
    ILayerEditPort Edit { get; }

    /// <summary>
    /// Renders layer and mask thumbnails (doc 12), consumed through LayerThumbnailQueue rather than
    /// called directly — the queue owns the 250 ms debounce and cancel-superseded contract this
    /// interface itself says nothing about.
    /// </summary>
    ILayerThumbnailRenderer Thumbnails { get; }

    /// <summary>
    /// The document's stroke path. Separate from <see cref="Edit"/> because a stroke is a continuous
    /// gesture with sub-frame updates, not a discrete command.
    /// </summary>
    IDocumentPaintPort Paint { get; }

    /// <summary>
    /// The document's selection path. Separate from <see cref="Edit"/> because a selection is not a
    /// layer edit, and asynchronous because a selection refusal is only knowable asynchronously — see
    /// <see cref="IDocumentSelectionPort"/>'s own remarks.
    /// </summary>
    IDocumentSelectionPort Selection { get; }

    /// <summary>The document's move and free-transform path (FR-XFRM-05, FR-XFRM-09).</summary>
    IDocumentTransformPort Transform { get; }

    /// <summary>
    /// The document's on-canvas text-editing path (FR-TXT-01). Session-scoped like <see cref="Paint"/>
    /// and <see cref="Transform"/>, and sharing the same single interactive slot the engine allows per
    /// document — which is why the type tool commits or cancels its session before anything else can
    /// start a gesture.
    /// </summary>
    IDocumentTextPort Text { get; }

    /// <summary>
    /// The document's save path (FR-FILE-01/02). Separate from <see cref="Edit"/> because a save is not
    /// a document command: it never enters history, and it clears the saved marker rather than moving it.
    /// </summary>
    /// <summary>
    /// The document's shape create/edit path (FR-TXT-06/07, FR-DOC-11). Session-scoped like
    /// <see cref="Text"/>, and sharing the document's single interactive slot with it, so a shape drag
    /// and a brush stroke cannot overlap.
    /// </summary>
    IDocumentShapePort Shapes { get; }

    /// <summary>
    /// The document's gradient path (FR-TOOL-06). Session-scoped like <see cref="Shapes"/>, and pinning
    /// its own baseline the same way, so a drag previews on the canvas and folds into one undo step.
    /// </summary>
    IDocumentGradientPort Gradient { get; }

    IDocumentSavePort Save { get; }

    /// <summary>
    /// The document's export path (FR-FILE-03/04/10). Distinct from <see cref="Save"/>: an export
    /// composites and encodes to another format and NEVER clears the saved marker, because the project
    /// is still unsaved after one.
    /// </summary>
    IExportPort Export { get; }

    /// <summary>
    /// The document's undo log, as snapshots a panel can render and jump through. Distinct from
    /// <see cref="IsDirty"/>, which is only the saved marker this surface republishes for the tab.
    /// </summary>
    IHistoryFeed History { get; }

    /// <summary>
    /// The document's adjustment-layer scrub path (FR-UI-06, doc 06). Session-scoped, one gesture at a
    /// time, and shares the document's single interactive slot with <see cref="Paint"/> and
    /// <see cref="Transform"/> — the engine allows only one live gesture per document.
    /// </summary>
    IAdjustmentScrubPort Scrub { get; }

    /// <summary>
    /// The layers panel's opacity-drag path (FR-UI-05). Shares the document's single interactive slot
    /// with <see cref="Scrub"/>, <see cref="Paint"/>, <see cref="Transform"/> and <see cref="Text"/> —
    /// the engine allows one live gesture per document, so an opacity drag and a brush stroke cannot
    /// overlap.
    /// </summary>
    ILayerScrubPort LayerScrub { get; }

    /// <summary>
    /// The document's engine-computed histogram (doc 06), the underlay the Curves and Levels editors
    /// draw behind their controls.
    /// </summary>
    IHistogramPort Histogram { get; }

    /// <summary>
    /// The whole document's composite, fitted inside <paramref name="maxSize"/> on its long edge and never enlarged
    /// (spec §6.2's Navigator), rendered off the caller's thread. Null from a surface with no engine document behind
    /// it, which is what the default body answers, so test surfaces need nothing.
    /// </summary>
    Task<ThumbnailBitmap?> RenderCompositeThumbnailAsync(int maxSize, CancellationToken ct) =>
        Task.FromResult<ThumbnailBitmap?>(null);

    IInpaintPort Inpaint { get; }

    /// <summary>
    /// Opens a develop session (spec §3.4). Asynchronous because the engine entry point this adapts,
    /// Document.BeginDevelopAsync, awaits the write gate rather than blocking — a blocking wait on the
    /// UI thread could hang forever against an in-flight document close (NFR-19). Session-scoped like
    /// <see cref="Scrub"/>, and shares the document's single interactive slot with every other gesture
    /// listed here.
    /// </summary>
    Task<IDocumentDevelopPort> BeginDevelopAsync(CancellationToken ct = default);

    /// <summary>Whether the bottom layer was painted since Develop last captured or committed it. False by default.</summary>
    bool BaseLayerChangedSinceDevelop => false;

    /// <summary>
    /// Opens a develop session that starts again from the bottom layer as it is now, with default settings and no
    /// raw link. Defaults to an ordinary open.
    /// </summary>
    Task<IDocumentDevelopPort> BeginDevelopFromCurrentAsync(CancellationToken ct = default) => BeginDevelopAsync(ct);

    IFrameSource CreateFrameSource(in ViewportSpec spec);

    /// <summary>
    /// Closes through DocumentManager.CloseAsync(DocumentId) (Documents/DocumentManager.cs:106) — the
    /// only public close path. It drains recovery, awaits the internal Document.CloseAsync and raises
    /// Changed(Closed); Document's own public IDisposable.Dispose (Document.cs:723) releases the write
    /// gate and is not a close.
    /// </summary>
    Task CloseAsync();
}
