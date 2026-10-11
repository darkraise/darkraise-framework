namespace Darkraise.Win32UI.Controls.Symbols;

using System.Collections.Generic;

/// <summary>The category of a <see cref="DocumentSymbol"/> — drives the glyph shown in the outline / breadcrumbs.</summary>
public enum SymbolKind
{
    Namespace,
    Class,
    Interface,
    Enum,
    Struct,
    Method,
    Function,
    Constructor,
    Property,
    Field,
    Variable,

    /// <summary>An object literal or object-valued entry.</summary>
    ObjectLiteral,
}

/// <summary>
/// A named region of the document (class, method, …) with optional nested children, produced by an
/// <see cref="IDocumentSymbolProvider"/>. Drives Go-to-Symbol and the breadcrumb scope chain.
/// </summary>
public sealed class DocumentSymbol
{
    public required string Name { get; init; }

    /// <summary>Optional trailing detail (e.g. a signature or type), shown muted.</summary>
    public string? Detail { get; init; }

    public SymbolKind Kind { get; init; }

    /// <summary>Line the symbol's declaration starts on (where navigation lands).</summary>
    public required int Line { get; init; }

    private readonly int _endLine;

    /// <summary>Last line of the symbol's extent (its body), for scope-containment tests. Defaults to <see cref="Line"/>.</summary>
    public int EndLine
    {
        get => _endLine > 0 ? _endLine : Line;
        init => _endLine = value;
    }

    public int Column { get; init; }

    public IReadOnlyList<DocumentSymbol> Children { get; init; } = [];
}
