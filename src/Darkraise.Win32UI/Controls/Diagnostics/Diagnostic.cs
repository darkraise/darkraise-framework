namespace Darkraise.Win32UI.Controls.Diagnostics;

/// <summary>Severity of a <see cref="Diagnostic"/>, ordered most-to-least severe (drives colour and which marker wins on a line).</summary>
public enum DiagnosticSeverity
{
    Error,
    Warning,
    Info,
    Hint,
}

/// <summary>
/// A single problem reported by a host (compiler, linter, analyzer) for a span on one line. The editor renders
/// it as a squiggly underline plus a gutter marker, surfaces the message on hover, and navigates between them.
/// </summary>
public sealed class Diagnostic
{
    public required int Line { get; init; }

    /// <summary>Inclusive start column (0-based).</summary>
    public required int StartColumn { get; init; }

    /// <summary>Exclusive end column; clamped to the line, and widened to one character when empty.</summary>
    public required int EndColumn { get; init; }

    public required DiagnosticSeverity Severity { get; init; }

    public required string Message { get; init; }

    /// <summary>Optional origin (e.g. "csc", "eslint") shown alongside the message.</summary>
    public string? Source { get; init; }

    /// <summary>Optional identifier such as <c>CS0103</c>; a hover without a header shows it bold before the message.</summary>
    public string? Code { get; init; }
}
