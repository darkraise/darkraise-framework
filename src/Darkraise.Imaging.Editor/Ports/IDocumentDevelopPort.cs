using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The outcome of a develop commit. <see cref="BaseChangedUnderEdits"/> and
/// <see cref="BaseLayerEditsDiscarded"/> are two independent warnings the same commit can raise together
/// (spec §3.6/§3.7; engine codes <see cref="DevelopWarning.BaseChangedUnderEdits"/> and
/// <see cref="DevelopWarning.BaseLayerEditsDiscarded"/>): the first says layers stacked above the base
/// were painted against its OLD pixels, the second says a stroke painted on the base layer itself, since
/// Develop captured it, was just replaced. Collapsing them into one boolean would hide which of the two
/// happened.
/// </summary>
public readonly record struct DevelopCommitOutcome(bool Committed, bool BaseChangedUnderEdits, bool BaseLayerEditsDiscarded);

/// <summary>
/// What the canvas is showing while a develop session is open (spec §2.2). Two members, not three:
/// <c>SplitVertical</c> is out of scope for v0.18, and a mode the toggle can never reach would be a
/// dead branch every consumer had to switch on.
/// </summary>
public enum DevelopCompareMode
{
    /// <summary>The developed picture — the session's own parameters.</summary>
    Off,

    /// <summary>
    /// The picture as it was before developing. By the engine's identity guarantee the composite of
    /// <see cref="DevelopParameters.Defaults"/> IS the source, so this costs a frame copy and no kernel
    /// work.
    /// </summary>
    Before,
}

/// <summary>
/// The app's face on an open develop session. Mentions no engine Document, per the H2-01 port canon, so
/// every consumer above it is testable against a fake.
/// </summary>
public interface IDocumentDevelopPort : IAsyncDisposable
{
    /// <summary>
    /// The parameters as of the last <see cref="UpdateAsync"/>, or the session's opening parameters
    /// before the first one — reverted to those same opening parameters after <see cref="CancelAsync"/>.
    ///
    /// <para><b>Untouched by <see cref="SetCompareAsync"/>.</b> Compare changes what the canvas shows,
    /// never what the session holds: this is the record the ten-slider panel is rebuilt from on every
    /// tab switch, so reporting identity while the "before" picture is up would silently reset every
    /// slider the person had moved.</para>
    /// </summary>
    DevelopParameters Current { get; }

    /// <summary>
    /// The camera's own white-balance reading, or null when this document did not come from a raw file.
    /// Read-only and outside <see cref="Current"/> on purpose: it is not a parameter, so Reset cannot
    /// wipe it and no save can persist it stale (spec §3.6).
    /// </summary>
    DevelopCameraReading? CameraReading { get; }

    /// <summary>
    /// The camera profiles that match this document's camera (spec §3.5/§4), Adobe Standard first, or
    /// empty when this document did not come from a raw file. Read-only and outside <see cref="Current"/>
    /// on purpose, like <see cref="CameraReading"/>: it is not a parameter, and it is computed once, from
    /// the same scan the reading came from.
    ///
    /// <para>Each entry already carries the identity a selection must persist -- a content SHA-256 and a
    /// byte length obtained from <c>CameraProfileStore.Select</c> -- rather than the store's own
    /// scan-time cache key, so a picker can copy <c>ContentHash</c>/<c>Length</c> straight onto
    /// <see cref="DevelopParameters.CameraProfileId"/>/<see cref="DevelopParameters.CameraProfileBytes"/>
    /// with no separate lookup of its own. When this document's own stored selection does not resolve to
    /// any of them, one placeholder entry is appended so a picker can show it as unavailable rather than
    /// silently landing on something else.
    /// </para>
    /// </summary>
    IReadOnlyList<CameraProfileInfo> CameraProfiles { get; }

    /// <summary>
    /// True when this session opened a develop state that has never come from a file and has never
    /// been committed (<see cref="DevelopState.IsFirstDevelopEntry"/>) -- the one moment a null
    /// <see cref="Current"/>.<see cref="DevelopParameters.CameraProfileId"/> cannot yet be a deliberate
    /// choice to keep. A picker uses this to auto-select spec §3.5's default on a genuinely first entry
    /// without ever re-asserting itself over a person's already-kept "Embedded matrix" choice on a
    /// later re-entry.
    /// </summary>
    bool IsFirstDevelopEntry { get; }

    /// <summary>The pending crop (D115): the committed one until <see cref="UpdateCropAsync"/> moves
    /// it, and the committed one again after <see cref="CancelAsync"/>.</summary>
    DevelopCrop Crop { get; }

    /// <summary>Whether the canvas shows the turned photograph on its square (D116).</summary>
    bool CropMode { get; }

    /// <summary>The photograph's size after its orientation, which crop-mode coordinates and the
    /// frame's clamps are measured against.</summary>
    SizeI OrientedSize { get; }

    /// <summary>True when entering re-captured the picture because its base layer had been reshaped
    /// by something Develop cannot follow (D114), so the earlier settings and any raw link are gone.</summary>
    bool Recaptured { get; }

    /// <summary>What the canvas is showing. <see cref="DevelopCompareMode.Off"/> until asked otherwise.</summary>
    DevelopCompareMode CompareMode { get; }

    /// <summary>
    /// Shows the developed picture or the one before it, without entering undo history and without
    /// disturbing <see cref="Current"/>. Idempotent: setting the mode it is already in does nothing.
    /// </summary>
    Task SetCompareAsync(DevelopCompareMode mode);

    /// <summary>Previews <paramref name="parameters"/> on-canvas without entering undo history.</summary>
    Task UpdateAsync(DevelopParameters parameters);

    /// <summary>Previews <paramref name="crop"/>, in or out of crop mode, with the current parameters.</summary>
    Task UpdateCropAsync(DevelopCrop crop, bool cropMode);

    /// <summary>
    /// Shows one Sharpening control's grey analysis in place of the photograph, or the photograph again for
    /// <see cref="SharpeningPreview.None"/>, without touching <see cref="Current"/> or undo history (D124).
    /// The default does nothing, so a port with no canvas, and every implementation written before
    /// v0.37, keeps compiling.
    /// </summary>
    Task SetPreviewAsync(SharpeningPreview mode) => Task.CompletedTask;

    /// <summary>
    /// A small render of <paramref name="parameters"/> over this session's picture, at most
    /// <paramref name="maxSize"/> on its long edge, for preset thumbnails (spec §7.3). Rendered off the UI
    /// thread; it neither previews nor touches <see cref="Current"/>. The default answers null, so a port
    /// with no picture, and every implementation written before thumbnails existed, keeps compiling.
    /// </summary>
    Task<ThumbnailBitmap?> RenderThumbnailAsync(DevelopParameters parameters, int maxSize, CancellationToken ct) =>
        Task.FromResult<ThumbnailBitmap?>(null);

    /// <summary>
    /// Bakes the current parameters, and any pending crop, into the base layer as one undo step.
    /// <paramref name="progress"/> is accepted for signature parity with this codebase's other
    /// commit-shaped ports, but the engine entry point this adapts —
    /// InteractiveSession&lt;DevelopSessionValue&gt;.CommitAsync — carries no
    /// progress channel of its own, so nothing here can report through it yet.
    /// </summary>
    Task<DevelopCommitOutcome> CommitAsync(IProgress<double>? progress, CancellationToken ct);

    /// <summary>Discards every preview and leaves the document exactly as the session opened it.</summary>
    Task CancelAsync();
}
