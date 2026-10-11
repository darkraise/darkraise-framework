namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Multi-line tokenizer carry-state. Threaded line-to-line so a tokenizer can resume an
/// unterminated construct (block comment, multi-line / template / triple-quoted string) on
/// the next line. The meaning of <see cref="Context"/> and <see cref="Data"/> is private to
/// each <see cref="ISyntaxTokenizer"/> — the control treats this as opaque, resetting it to
/// <c>default</c> at the first line of the document.
/// </summary>
/// <remarks>
/// Caching the start-state of every line is what makes incremental re-tokenization possible
/// for a future editor: after an edit, only the changed line and following lines whose
/// start-state changed need re-running.
/// </remarks>
public struct TokenizerState : IEquatable<TokenizerState>
{
    /// <summary>Tokenizer-defined context selector (0 = neutral / top level).</summary>
    public int Context { get; set; }

    /// <summary>Tokenizer-defined auxiliary datum (e.g. a string delimiter char or nesting depth).</summary>
    public int Data { get; set; }

    public readonly bool Equals(TokenizerState other) => Context == other.Context && Data == other.Data;

    public override readonly bool Equals(object? obj) => obj is TokenizerState s && Equals(s);

    public override readonly int GetHashCode() => HashCode.Combine(Context, Data);

    public static bool operator ==(TokenizerState a, TokenizerState b) => a.Equals(b);

    public static bool operator !=(TokenizerState a, TokenizerState b) => !a.Equals(b);
}
