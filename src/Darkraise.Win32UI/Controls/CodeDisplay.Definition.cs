namespace Darkraise.Win32UI.Controls;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls.Navigation;

public partial class CodeDisplay
{
    private const string NoDefinitionFound = "No definition found";

    private readonly List<IDefinitionProvider> _definitionProviders = [];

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

    /// <summary>Remove all definition providers.</summary>
    public void ClearDefinitionProviders() => _definitionProviders.Clear();

    /// <summary>Go to the definition of what is at the caret.</summary>
    public void GoToDefinition()
    {
        EnsureInputLayout();
        DismissHover();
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
