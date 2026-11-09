// src/Darkraise.Imaging.Editor/Ports/TextPorts.cs
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The outcome of asking to re-enter an existing layer: exactly one of <see cref="Handle"/> and
/// <see cref="RefusalReason"/> is non-null. Shaped like <see cref="StrokeStart"/> and for the same
/// reason — double-clicking the background with the Type tool is a routine thing to do, and the status
/// bar can say "that is not a text layer" out loud where an exception can only crash.
/// </summary>
public readonly record struct TextEditStart
{
    private TextEditStart(ITextEditHandle? handle, string? refusalReason)
    {
        Handle = handle;
        RefusalReason = refusalReason;
    }

    public ITextEditHandle? Handle { get; }
    public string? RefusalReason { get; }

    public static TextEditStart Started(ITextEditHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return new TextEditStart(handle, null);
    }

    public static TextEditStart Refused(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new TextEditStart(null, reason);
    }
}

/// <summary>
/// One live text edit. Mirrors the engine's <c>ITextEditSession</c> plus the commit and cancel it
/// inherits from <c>IInteractiveSession</c>, minus <c>Update</c> — text operations are named methods,
/// never an opaque input value, so the app has no use for the ordered-mailbox shape underneath.
///
/// <para>Disposing without committing cancels, matching <see cref="IStrokeHandle"/>.</para>
/// </summary>
public interface ITextEditHandle : IDisposable
{
    /// <summary>
    /// Whether the live edit holds anything that would composite. Read on a tool switch, which commits
    /// an inked session and cancels an empty one (spec §2.2) — committing empty would leave a row in
    /// the layers panel that draws nothing. Answered by the engine, which owns the text: a copy kept on
    /// this side would have to reproduce grapheme-aware deletion to stay right.
    /// </summary>
    bool HasInk { get; }

    /// <summary>
    /// Point text or a wrapping paragraph. The overlay needs it to decide whether there is a box
    /// worth drawing edges for, and a session re-entered through
    /// <see cref="IDocumentTextPort.BeginExistingLayer"/> is the case the app cannot answer for
    /// itself: it never saw the gesture that created the layer.
    /// </summary>
    TextKind Kind { get; }

    /// <summary>
    /// The layer's current style, so the styling strip can show what is actually on the picture
    /// when a session re-enters a layer the app never styled.
    /// </summary>
    TextStyle Style { get; }

    /// <summary>The text selected in the live edit, or empty: what Copy and Cut take while typing (D136).</summary>
    string SelectedText { get; }

    void InsertText(string text);
    void DeleteBackward();
    void DeleteForward();
    void MoveCaret(CaretMove move, bool extend);
    void SetCaretFromPoint(PointD point, bool extend);
    void SelectAll();
    void SetLayerStyle(TextStyle style);
    void SetSelectionRunStyle(RunStyleOverrides styleOverrides);
    void SetBoxSize(SizeD size);

    /// <summary>
    /// Caret box, selection rectangles and layout extent, in DOCUMENT space — which is what an
    /// on-canvas overlay needs, and is the reason the overlay converts nothing but coordinates.
    /// </summary>
    event Action<TextEditGeometry>? GeometryChanged;

    Task<CommandResult> CommitAsync(CancellationToken ct = default);
    void Cancel();
}

/// <summary>
/// The shell's on-canvas text-editing path into a document (FR-TXT-01). Names engine primitives and
/// text-model types only — never <c>Document</c> — per the H2-01 port canon.
///
/// <para>The three methods are the three entry gestures, and their return types differ on purpose. A
/// new point or paragraph text validates nothing about a document, so it has no refusal shape; the one
/// way it can fail is an engine with no text backend, which throws <see cref="TextBackendUnavailableException"/>
/// from either method, and the caller that opens new text catches it.
/// Re-entry can fail for document reasons, because it names a layer that may be missing, of the wrong
/// kind, or locked, so it returns a <see cref="TextEditStart"/> that carries the refusal (and reports a
/// missing text backend the same way).</para>
/// </summary>
public interface IDocumentTextPort
{
    ITextEditHandle BeginPointText(PointD anchor, TextStyle style);
    ITextEditHandle BeginParagraphText(RectD box, TextStyle style);
    TextEditStart BeginExistingLayer(LayerId layer, PointD? hitPoint = null);
}
