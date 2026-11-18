namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls.Navigation;

public partial class CodeDisplay
{
    private const string NoDefinitionFound = "No definition found";

    private readonly List<IDefinitionProvider> _definitionProviders = [];
    private readonly List<IAsyncDefinitionProvider> _asyncDefinitionProviders = [];
    private AsyncDefinitionRequest? _asyncDefinition;

    // What one Go to Definition asked about; an answer counts only while document and caret are as they were.
    private sealed class AsyncDefinitionRequest(long version, int line, int column)
    {
        public CancellationTokenSource Cancel { get; } = new();
        public long Version { get; } = version;
        public int Line { get; } = line;
        public int Column { get; } = column;
        public int Pending { get; set; }
    }

    /// <summary>Raised when Go to Definition lands in another document; the host opens
    /// <see cref="DefinitionResult.Document"/> at its line and column.</summary>
    public event Action<DefinitionResult>? DefinitionRequested;

    /// <summary>Raised when Go to Definition has nowhere to go: a provider's <see cref="DefinitionResult.Missing"/>
    /// message, or "No definition found" when no provider answered.</summary>
    public event Action<string>? DefinitionMissed;

    /// <summary>Register a definition provider; providers are asked in order and the first non-null answer wins.</summary>
    public void AddDefinitionProvider(IDefinitionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _definitionProviders.Add(provider);
    }

    /// <summary>
    /// Register a provider whose answer arrives later. It is asked only when no synchronous provider answered; the first
    /// non-null answer applies if the document and caret are unchanged since Go to Definition, and otherwise, or when
    /// none answers, <see cref="DefinitionMissed"/> reports "No definition found".
    /// </summary>
    public void AddAsyncDefinitionProvider(IAsyncDefinitionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _asyncDefinitionProviders.Add(provider);
    }

    /// <summary>Remove all definition providers.</summary>
    public void ClearDefinitionProviders() => _definitionProviders.Clear();

    /// <summary>Go to the definition of what is at the caret.</summary>
    public void GoToDefinition()
    {
        EnsureInputLayout();
        DismissHover();
        CancelAsyncDefinition();
        var context = new DefinitionContext
        {
            Language = _language,
            LineCount = _document.LineCount,
            GetLine = _document.GetLine,
            Line = _caretLine,
            Column = _caretCol,
        };

        DefinitionResult? answer = null;
        foreach (var provider in _definitionProviders)
        {
            answer = provider.GetDefinition(context);
            if (answer is not null)
                break;
        }

        if (answer is null && StartAsyncDefinition(context))
            return;
        ApplyDefinition(answer);
    }

    private void ApplyDefinition(DefinitionResult? answer)
    {
        if (answer is null || answer.Message is not null)
        {
            DefinitionMissed?.Invoke(answer?.Message ?? NoDefinitionFound);
            return;
        }

        if (answer.Document is not null)
        {
            DefinitionRequested?.Invoke(answer);
            return;
        }

        GoToPosition(answer.Line, answer.Column);
    }

    private bool StartAsyncDefinition(DefinitionContext context)
    {
        var request = new AsyncDefinitionRequest(DocumentVersion, _caretLine, _caretCol);
        var asked = new List<Task<DefinitionResult?>>(_asyncDefinitionProviders.Count);
        foreach (var provider in _asyncDefinitionProviders)
        {
            try
            {
                asked.Add(provider.GetDefinitionAsync(context, request.Cancel.Token));
            }
            catch (Exception)
            {
                // a provider that fails answers nothing
            }
        }
        if (asked.Count == 0)
            return false;
        request.Pending = asked.Count;
        _asyncDefinition = request;
        foreach (var pending in asked)
            PostArrival(pending, done => OnAsyncDefinitionArrived(request, done));
        return true;
    }

    private void CancelAsyncDefinition()
    {
        if (_asyncDefinition is not { } request)
            return;
        _asyncDefinition = null;
        request.Cancel.Cancel();
    }

    private void OnAsyncDefinitionArrived(AsyncDefinitionRequest request, Task<DefinitionResult?> done)
    {
        if (!ReferenceEquals(request, _asyncDefinition) || request.Cancel.IsCancellationRequested)
            return;
        request.Pending--;
        DefinitionResult? answer = done.IsCompletedSuccessfully ? done.Result : null;
        if (answer is null && request.Pending > 0)
            return;
        CancelAsyncDefinition(); // the first non-null answer wins
        bool unchanged = DocumentVersion == request.Version && _caretLine == request.Line && _caretCol == request.Column;
        ApplyDefinition(unchanged ? answer : null);
    }

    /// <summary>Put a single caret at (line, column), both 0-based and clamped to the document, and scroll it into view.</summary>
    public void GoToPosition(int line, int column)
    {
        line = Math.Clamp(line, 0, _document.LineCount - 1);
        column = Math.Clamp(column, 0, _document.GetLine(line).Length);
        _secondaryCarets.Clear();
        _coalesceBroken = true;
        MoveCaret(line, column, extend: false);
    }
}
