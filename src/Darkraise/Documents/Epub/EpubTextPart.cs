namespace Darkraise.Documents.Epub;

internal enum EpubTextPartKind : byte
{
    /// <summary>Characters that are written as they are; white space may be written as another one.</summary>
    Literal,

    /// <summary>A <c>&amp;</c> or <c>&lt;</c> that is not escaped, or a reference without its <c>;</c>.</summary>
    Bare,

    /// <summary>One character that is written as a reference.</summary>
    Reference,

    /// <summary>What is no text and never deleted. A line break is read as a space, everything else as U+FFFC.</summary>
    Object,

    /// <summary>White space after a space; it is not in the text.</summary>
    WhiteSpace,

    /// <summary>A soft hyphen; it is not in the text.</summary>
    SoftHyphen,
}

/// <summary>A piece of a passage and its place in the source. The parts of a passage are in the order of both.</summary>
internal readonly record struct EpubTextPart(
    EpubTextPartKind Kind,
    bool IsInCData,
    int TextStart,
    int TextLength,
    int SourceStart,
    int SourceLength
)
{
    internal int TextEnd => TextStart + TextLength;

    internal int SourceEnd => SourceStart + SourceLength;
}
