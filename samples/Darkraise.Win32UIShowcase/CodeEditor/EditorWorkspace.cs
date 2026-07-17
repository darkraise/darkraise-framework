namespace Darkraise.Win32UIShowcase.CodeEditor;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;

/// <summary>
/// Non-visual editor state (spec §6, view-first): the open-document list, dirty tracking
/// against per-document baselines, and the one-shot fake analysis (the track's sanctioned
/// timer exception — spec §5.10). Raises plain C# events the window subscribes to; no
/// DarkraiseScreen, no ViewLocator.
/// </summary>
public sealed class EditorWorkspace : IDisposable
{
    public sealed class OpenDocument
    {
        public required string FileName { get; init; }
        public required string Baseline { get; set; }
        public required bool IsPlaceholder { get; init; }
        public required CodeLanguage Language { get; init; }
        public bool IsDirty { get; internal set; }
    }

    private readonly List<OpenDocument> _open = [];
    private Timer? _analysisTimer;

    public EditorWorkspace()
    {
        foreach (var seed in SeedData.Documents)
            _open.Add(CreateDocument(seed.FileName, seed.Code, seed.Baseline));
    }

    public IReadOnlyList<OpenDocument> OpenDocuments => _open;

    /// <summary>Raised when a document's dirty flag flips (either direction).</summary>
    public event Action<OpenDocument>? DirtyChanged;

    /// <summary>Raised when the fake analysis completes and diagnostics publish.</summary>
    public event Action? AnalysisCompleted;

    public bool AnalysisDone { get; private set; }

    public int ErrorCount => AnalysisDone ? SeedData.CodeEditorDiagnostics.Count(d => d.Severity == DiagnosticSeverity.Error) : 0;

    public int WarningCount =>
        AnalysisDone
            ? SeedData.CodeEditorDiagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning)
                + SeedData.CompletionSessionDiagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning)
            : 0;

    /// <summary>The seeded content for <paramref name="fileName"/>, or null for a tab already open.</summary>
    public OpenDocument? Open(string fileName)
    {
        if (_open.Any(d => d.FileName == fileName))
            return null;
        var seed = SeedData.Documents.FirstOrDefault(d => d.FileName == fileName);
        var doc = seed is not null
            ? CreateDocument(seed.FileName, seed.Code, seed.Baseline)
            : CreateDocument(fileName, SeedData.PlaceholderCode(fileName), null, placeholder: true);
        _open.Add(doc);
        return doc;
    }

    public string SeedCodeFor(OpenDocument doc) =>
        SeedData.Documents.FirstOrDefault(d => d.FileName == doc.FileName)?.Code ?? SeedData.PlaceholderCode(doc.FileName);

    /// <summary>Closing discards edits (spec §5.6): the document simply leaves the open set.</summary>
    public void Close(OpenDocument doc) => _open.Remove(doc);

    public void UpdateDirty(OpenDocument doc, string currentText)
    {
        bool dirty = !doc.IsPlaceholder && currentText != doc.Baseline;
        if (dirty == doc.IsDirty)
            return;
        doc.IsDirty = dirty;
        DirtyChanged?.Invoke(doc);
    }

    /// <summary>File → Save: the baseline becomes the current text and the dot clears.</summary>
    public void Save(OpenDocument doc, string currentText)
    {
        doc.Baseline = currentText;
        UpdateDirty(doc, currentText);
    }

    /// <summary>Arm the one-shot analysis timer; <paramref name="post"/> marshals to the UI thread.</summary>
    public void StartAnalysis(TimeSpan delay, Action<Action> post)
    {
        _analysisTimer?.Dispose();
        _analysisTimer = new Timer(
            _ =>
            {
                _analysisTimer?.Dispose();
                _analysisTimer = null;
                post(CompleteAnalysisNow);
            },
            null,
            delay,
            Timeout.InfiniteTimeSpan
        );
    }

    public void CompleteAnalysisNow()
    {
        if (AnalysisDone)
            return;
        AnalysisDone = true;
        AnalysisCompleted?.Invoke();
    }

    public void Dispose()
    {
        _analysisTimer?.Dispose();
        _analysisTimer = null;
    }

    /// <summary>Test seam: true while the one-shot analysis timer is armed (before it fires or the
    /// workspace is disposed) — lets a teardown test prove the hook actually killed the timer.</summary>
    internal bool IsAnalysisTimerActiveForTest => _analysisTimer is not null;

    private static OpenDocument CreateDocument(string fileName, string code, string? baseline, bool placeholder = false)
    {
        var doc = new OpenDocument
        {
            FileName = fileName,
            Baseline = baseline ?? code,
            IsPlaceholder = placeholder,
            Language = SeedData.LanguageFor(fileName),
        };
        doc.IsDirty = !placeholder && code != doc.Baseline;
        return doc;
    }
}
