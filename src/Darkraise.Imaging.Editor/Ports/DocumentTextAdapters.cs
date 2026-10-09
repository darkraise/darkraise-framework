// src/Darkraise.Imaging.Editor/Ports/DocumentTextAdapters.cs
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps the engine's on-canvas text session. <c>Document.BeginTextEdit</c> shipped with the text stack
/// and had no caller in <c>src/</c> at all until the type tool; this is that caller.
/// </summary>
public sealed class DocumentTextPort : IDocumentTextPort
{
    private readonly Document _document;
    private readonly Action<Action> _post;

    /// <param name="post">
    /// The UI-thread marshaller GeometryChanged is delivered through. The engine raises it on an
    /// interactive worker lane (TextEditSession.NotifyGeometry), so an overlay subscribing directly
    /// would be painting caret rectangles from an engine thread. Null is MessageLoop.BeginInvoke, the
    /// same default HistoryLogFeed and DocumentLayerTreeSource take; a headless test passes a
    /// synchronous one.
    /// </param>
    /// <param name="document">The engine document whose text layers the port edits.</param>
    public DocumentTextPort(Document document, Action<Action>? post = null)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _post = post ?? MessageLoop.BeginInvoke;
    }

    public ITextEditHandle BeginPointText(PointD anchor, TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new TextEditHandle(_document.BeginTextEdit(TextEditDescriptor.NewPointText(anchor, style)), _post);
    }

    public ITextEditHandle BeginParagraphText(RectD box, TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new TextEditHandle(_document.BeginTextEdit(TextEditDescriptor.NewParagraphText(box, style)), _post);
    }

    public TextEditStart BeginExistingLayer(LayerId layer, PointD? hitPoint = null)
    {
        try
        {
            return TextEditStart.Started(
                new TextEditHandle(_document.BeginTextEdit(TextEditDescriptor.ForLayer(layer, hitPoint)), _post)
            );
        }
        // TextEditSession's constructor validates the target and drops its pin before rethrowing, so
        // the document is untouched by the time we get here. Named explicitly rather than caught via
        // their ImagingException base — the same discipline DocumentPaintPort follows — so an
        // unrelated engine fault still propagates instead of being downgraded to a status-bar line.
        catch (InvalidLayerOperationException ex)
        {
            return TextEditStart.Refused(ex.Message);
        }
        catch (LayerLockedException ex)
        {
            return TextEditStart.Refused(ex.Message);
        }
        // An engine with no text backend refuses every session (EngineOptions.Text is null); any other
        // NotSupportedException is an engine fault and still propagates.
        catch (NotSupportedException ex) when (ex.Message.Contains("EngineOptions.Text", StringComparison.Ordinal))
        {
            return TextEditStart.Refused(ex.Message);
        }
    }

    private sealed class TextEditHandle : ITextEditHandle
    {
        private readonly ITextEditSession _session;
        private readonly Action<Action> _post;

        public TextEditHandle(ITextEditSession session, Action<Action> post)
        {
            _session = session;
            _post = post;
            _session.GeometryChanged += OnGeometry;
        }

        public bool HasInk => _session.HasInk;

        public TextKind Kind => _session.Kind;

        public TextStyle Style => _session.Style;

        public event Action<TextEditGeometry>? GeometryChanged;

        private void OnGeometry(TextEditGeometry geometry)
        {
            if (GeometryChanged is { } handler)
                _post(() => handler(geometry));
        }

        public void InsertText(string text) => _session.InsertText(text);

        public void DeleteBackward() => _session.DeleteBackward();

        public void DeleteForward() => _session.DeleteForward();

        public void MoveCaret(CaretMove move, bool extend) => _session.MoveCaret(move, extend);

        public void SetCaretFromPoint(PointD point, bool extend) => _session.SetCaretFromPoint(point, extend);

        public void SelectAll() => _session.SelectAll();

        public void SetLayerStyle(TextStyle style) => _session.SetLayerStyle(style);

        public void SetSelectionRunStyle(RunStyleOverrides styleOverrides) => _session.SetSelectionRunStyle(styleOverrides);

        public void SetBoxSize(SizeD size) => _session.SetBoxSize(size);

        public Task<CommandResult> CommitAsync(CancellationToken ct = default) => _session.CommitAsync(ct);

        public void Cancel() => _session.Cancel();

        public void Dispose()
        {
            _session.GeometryChanged -= OnGeometry;
            _session.Dispose();
        }
    }
}
