namespace Darkraise.Win32UI.Controls.Completion;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>The call site the caret is inside, handed to an <see cref="ISignatureHelpProvider"/>.</summary>
public sealed class SignatureHelpContext
{
    public required int Line { get; init; }

    public required int Column { get; init; }

    public required string LineText { get; init; }

    public required CodeLanguage Language { get; init; }

    /// <summary>The identifier immediately before the call's opening parenthesis.</summary>
    public required string FunctionName { get; init; }

    /// <summary>Zero-based index of the argument the caret is in (counted by top-level commas).</summary>
    public required int ActiveParameter { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads a document line (0-based).</summary>
    public required Func<int, string> GetLine { get; init; }

    /// <summary>The position of the call's opening parenthesis (0-based), which may be on an earlier line.</summary>
    public required int CallLine { get; init; }

    public required int CallColumn { get; init; }
}

/// <summary>One parameter of a signature.</summary>
public sealed class SignatureParameter
{
    /// <summary>The parameter's display text, e.g. "int count" — also matched within the signature label to highlight it.</summary>
    public required string Label { get; init; }
}

/// <summary>A function signature shown while typing arguments, with the active parameter highlighted.</summary>
public sealed class SignatureHelp
{
    /// <summary>The full signature text, e.g. "Substring(int startIndex, int length)".</summary>
    public required string Label { get; init; }

    public IReadOnlyList<SignatureParameter> Parameters { get; init; } = [];
}

/// <summary>
/// Supplies the signature of the call the caret is inside (triggered on '(' and ','). The first provider to
/// return non-null wins. The editor computes the active-parameter index and highlights it.
/// </summary>
public interface ISignatureHelpProvider
{
    SignatureHelp? GetSignatureHelp(SignatureHelpContext context);
}
