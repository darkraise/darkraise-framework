namespace Darkraise.Win32UI.Controls.Symbols;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>Read-only document state handed to an <see cref="IDocumentSymbolProvider"/>.</summary>
public sealed class SymbolContext
{
    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    public required Func<int, string> GetLine { get; init; }
}

/// <summary>
/// Produces the outline (a tree of <see cref="DocumentSymbol"/>) for the document — used by Go-to-Symbol and
/// the breadcrumb scope chain. The first provider to return a non-empty tree wins.
/// </summary>
public interface IDocumentSymbolProvider
{
    IReadOnlyList<DocumentSymbol> GetSymbols(SymbolContext context);
}
