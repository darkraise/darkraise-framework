using System;
using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Formula;

/// <summary>Token kinds, named as upstream names them: <c>(</c> is a brace and <c>[</c> a paren.</summary>
public enum FormulaTokenKind
{
    WhiteSpace,
    Number,
    OpenBrace,
    CloseBrace,
    OpenParen,
    CloseParen,
    DotDot,
    Semicolon,
    Less,
    Greater,
    LessOrEqual,
    GreaterOrEqual,
    Plus,
    Minus,
    Slash,
    Asterisk,
    Equal,
    NotEqual,
    Mod,
    Div,
    To,
    In,
    And,
    Or,
    Identifier,
    End,
}

internal readonly record struct FormulaToken(FormulaTokenKind Kind, int Start, int End, string Text);

public abstract record FormulaExpression;

public sealed record NumberExpression(double Value) : FormulaExpression;

/// <summary><see cref="ParameterIndex"/> is 0-based: <c>[p1]</c> is 0.</summary>
public sealed record ParameterExpression(int ParameterIndex) : FormulaExpression;

public sealed record RangePart(FormulaExpression From, FormulaExpression? To);

public sealed record RangeExpression(IReadOnlyList<RangePart> Ranges) : FormulaExpression;

public sealed record BinaryExpression(FormulaTokenKind Operator, FormulaExpression Left, FormulaExpression Right)
    : FormulaExpression;

public sealed record NegateExpression(FormulaExpression Operand) : FormulaExpression;

public sealed record FormulaError(int Position, string Message);

public sealed record FormulaParseResult(FormulaExpression? Expression, FormulaError? Error);

public sealed class FormulaSyntaxException(int position, string message) : Exception(message)
{
    public int Position { get; } = position;
}
