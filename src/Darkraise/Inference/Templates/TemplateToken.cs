namespace Darkraise.Inference.Templates;

internal enum TemplateTokenKind
{
    /// <summary>Text between the tags, which is written as it is.</summary>
    Data,
    VariableStart,
    VariableEnd,
    BlockStart,
    BlockEnd,
    Name,
    Text,
    Number,
    Operator,
    End,
}

/// <param name="Kind">What it is.</param>
/// <param name="Text">The characters; those of a <see cref="TemplateTokenKind.Text"/> without quotes and escapes.</param>
/// <param name="Line">The line it starts in, from 1.</param>
internal readonly record struct TemplateToken(TemplateTokenKind Kind, string Text, int Line);
