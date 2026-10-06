using System;
using System.Collections.Generic;
using System.Globalization;
using static Darkraise.Games.SpaceRanger.Quests.Formula.FormulaTokenKind;

namespace Darkraise.Games.SpaceRanger.Quests.Formula;

/// <summary>Port of upstream <c>formula/parser.ts</c>: precedence climbing over eight levels, where
/// <c>div</c> and <c>mod</c> bind tighter than <c>*</c> and <c>/</c>, as in TGE.</summary>
internal sealed class FormulaParser
{
    private const int MaxPrecedence = 8;

    private readonly FormulaScanner _scanner;
    private FormulaToken _current;

    private FormulaParser(FormulaScanner scanner)
    {
        _scanner = scanner;
        ReadNext();
    }

    public static FormulaExpression Parse(FormulaScanner scanner)
    {
        var parser = new FormulaParser(scanner);
        var expression = parser.ReadExpr(MaxPrecedence);
        if (parser._current.Kind != End)
            throw new FormulaSyntaxException(
                parser._current.Start,
                $"Unexpected '{parser._current.Text}' at {parser._current.Start}."
            );
        return expression;
    }

    private void ReadNext()
    {
        do _current = _scanner.Scan();
        while (_current.Kind == WhiteSpace);
    }

    private static bool IsBinaryAt(int precedence, FormulaTokenKind kind) =>
        precedence switch
        {
            8 => kind == Or,
            7 => kind == And,
            6 => kind is GreaterOrEqual or LessOrEqual or Greater or Less or Equal or NotEqual or In,
            5 => false,
            4 => kind == To,
            3 => kind is Plus or Minus,
            2 => kind is Asterisk or Slash,
            1 => kind is Div or Mod,
            _ => throw new ArgumentOutOfRangeException(nameof(precedence)),
        };

    private FormulaExpression ReadExpr(int precedence)
    {
        if (precedence == 0)
            return ReadPrimary();
        var left = ReadExpr(precedence - 1);
        while (true)
        {
            var kind = _current.Kind;
            if (kind == End || !IsBinaryAt(precedence, kind))
                return left;
            ReadNext();
            var right = ReadExpr(precedence - 1);
            left = new BinaryExpression(kind, left, right);
        }
    }

    private FormulaExpression ReadPrimary()
    {
        var token = _current;
        switch (token.Kind)
        {
            case Number:
                ReadNext();
                return new NumberExpression(ParseNumber(token.Text));
            case OpenParen:
                return ReadBrackets();
            case OpenBrace:
                ReadNext();
                var inner = ReadExpr(MaxPrecedence);
                if (_current.Kind != CloseBrace)
                    throw new FormulaSyntaxException(_current.Start, $"Expected ')' at {_current.Start}.");
                ReadNext();
                return inner;
            case Minus:
                ReadNext();
                return new NegateExpression(ReadPrimary());
            case End:
                throw new FormulaSyntaxException(token.Start, $"Expected a value at {token.Start}.");
            default:
                throw new FormulaSyntaxException(token.Start, $"Expected a value at {token.Start} but got '{token.Text}'.");
        }
    }

    private static double ParseNumber(string text) =>
        double.Parse(text.Replace(",", ".").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>Expects the current token to be <c>[</c>; returns after the matching <c>]</c>.</summary>
    private FormulaExpression ReadBrackets()
    {
        ReadNext();
        if (_current.Kind == Identifier)
        {
            var name = _current;
            if (
                name.Text.Length < 2
                || name.Text[0] != 'p'
                || !IsAsciiDigits(name.Text.AsSpan(1))
                || !int.TryParse(name.Text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            )
                throw new FormulaSyntaxException(name.Start, $"Unknown parameter '{name.Text}' at {name.Start}.");
            ReadNext();
            if (_current.Kind != CloseParen)
                throw new FormulaSyntaxException(_current.Start, $"Expected ']' at {_current.Start}.");
            ReadNext();
            return new ParameterExpression(number - 1);
        }

        var ranges = new List<RangePart>();
        while (true)
        {
            if (_current.Kind == Semicolon)
            {
                ReadNext();
                continue;
            }
            if (_current.Kind == CloseParen)
            {
                ReadNext();
                break;
            }
            var from = ReadExpr(MaxPrecedence);
            if (_current.Kind == DotDot)
            {
                ReadNext();
                ranges.Add(new RangePart(from, ReadExpr(MaxPrecedence)));
            }
            else if (_current.Kind is CloseParen or Semicolon)
                ranges.Add(new RangePart(from, null));
            else
                throw new FormulaSyntaxException(
                    _current.Start,
                    $"Unexpected '{_current.Text}' inside brackets at {_current.Start}."
                );
        }
        return new RangeExpression(ranges);
    }

    private static bool IsAsciiDigits(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
            if (!char.IsAsciiDigit(c))
                return false;
        return true;
    }
}
