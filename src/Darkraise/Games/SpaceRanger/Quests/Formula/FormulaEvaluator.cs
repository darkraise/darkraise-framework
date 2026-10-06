using System;
using System.Collections.Generic;
using static Darkraise.Games.SpaceRanger.Quests.Formula.FormulaTokenKind;

namespace Darkraise.Games.SpaceRanger.Quests.Formula;

public sealed class FormulaEvaluationException(string message) : Exception(message);

/// <summary>Port of upstream <c>formula/calculator.ts</c>. Values are doubles, clamped to ±<see cref="MaxNumber"/>
/// where upstream clamps, and never rounded here. Operands are evaluated left before right, which fixes the order
/// random draws are taken in.</summary>
public static class FormulaEvaluator
{
    public const double MaxNumber = 2_000_000_000;

    /// <summary><paramref name="parameters"/>[0] is <c>[p1]</c>; a <c>null</c> entry is a disabled parameter.</summary>
    public static double Evaluate(FormulaExpression expression, IReadOnlyList<double?> parameters, IQuestRandom random)
    {
        switch (expression)
        {
            case NumberExpression number:
                return number.Value;
            case ParameterExpression parameter:
                int index = parameter.ParameterIndex;
                if (index < 0 || index >= parameters.Count || parameters[index] is not { } value)
                    throw new FormulaEvaluationException($"Parameter p{index + 1} is not defined.");
                return value;
            case NegateExpression negate:
                return -Evaluate(negate.Operand, parameters, random);
            case RangeExpression range:
                return PickRandom(Ranges(range, parameters, random), random);
            case BinaryExpression binary:
                return Binary(binary, parameters, random);
            default:
                throw new ArgumentOutOfRangeException(nameof(expression));
        }
    }

    private static double Binary(BinaryExpression b, IReadOnlyList<double?> p, IQuestRandom random)
    {
        if (b.Operator == To)
            return PickRandom(ToRanges(b, p, random), random);
        if (b.Operator == In)
            return EvaluateIn(b, p, random);

        double left = Evaluate(b.Left, p, random);
        double right = Evaluate(b.Right, p, random);
        return b.Operator switch
        {
            Plus => Clamp(left + right),
            Minus => Clamp(left - right),
            Slash => Clamp(right != 0 ? left / right : DivideByZero(left)),
            Div => right != 0 ? Clamp(TowardZero(left / right)) : DivideByZero(left),
            Mod => Clamp(right != 0 ? left % right : DivideByZero(left)),
            Asterisk => Clamp(left * right),
            GreaterOrEqual => left >= right ? 1 : 0,
            Greater => left > right ? 1 : 0,
            LessOrEqual => left <= right ? 1 : 0,
            Less => left < right ? 1 : 0,
            Equal => left == right ? 1 : 0,
            NotEqual => left != right ? 1 : 0,
            And => Truthy(left) && Truthy(right) ? 1 : 0,
            Or => Truthy(left) || Truthy(right) ? 1 : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(b), b.Operator, "Not a binary operator."),
        };
    }

    private static double EvaluateIn(BinaryExpression b, IReadOnlyList<double?> p, IQuestRandom random)
    {
        bool reversed = b.Left is RangeExpression && b.Right is not RangeExpression;
        var left = reversed ? b.Right : b.Left;
        var right = reversed ? b.Left : b.Right;

        double value = Clamp(Evaluate(left, p, random));
        List<(double From, double To)>? ranges = right switch
        {
            RangeExpression range => Ranges(range, p, random),
            BinaryExpression { Operator: To } to => ToRanges(to, p, random),
            _ => null,
        };
        if (ranges is null)
            return value == Clamp(Evaluate(right, p, random)) ? 1 : 0;
        foreach (var (from, to) in ranges)
            if (value >= from && value <= to)
                return 1;
        return 0;
    }

    private static List<(double From, double To)> Ranges(RangeExpression range, IReadOnlyList<double?> p, IQuestRandom random)
    {
        var result = new List<(double From, double To)>(range.Ranges.Count);
        foreach (var part in range.Ranges)
        {
            double from = TowardZero(Evaluate(part.From, p, random));
            double to = part.To is null ? from : TowardZero(Evaluate(part.To, p, random));
            result.Add(from > to ? (to, from) : (from, to));
        }
        return result;
    }

    private static List<(double From, double To)> ToRanges(BinaryExpression b, IReadOnlyList<double?> p, IQuestRandom random)
    {
        var left = Side(b.Left);
        var right = Side(b.Right);

        double max = Math.Max(MaxOf(left), MaxOf(right));
        double min = Math.Min(MinOf(left), MinOf(right));
        return [(min, max)];

        List<(double From, double To)> Side(FormulaExpression side)
        {
            if (side is RangeExpression range)
                return Ranges(range, p, random);
            double value = TowardZero(Evaluate(side, p, random));
            return [(value, value)];
        }

        // Upstream seeds Math.max with 0 and Math.min with MAX_NUMBER; Math.Max/Min propagate NaN as JavaScript does.
        static double MaxOf(List<(double From, double To)> ranges)
        {
            double result = 0;
            foreach (var r in ranges)
                result = Math.Max(result, r.To);
            return result;
        }

        static double MinOf(List<(double From, double To)> ranges)
        {
            double result = MaxNumber;
            foreach (var r in ranges)
                result = Math.Min(result, r.From);
            return result;
        }
    }

    private static double PickRandom(List<(double From, double To)> ranges, IQuestRandom random)
    {
        double total = 0;
        foreach (var (from, to) in ranges)
            total += to - from + 1;

        double pick = random.Next(total);
        foreach (var (from, to) in ranges)
        {
            double length = to - from + 1;
            if (pick >= length)
                pick -= length;
            else
                return pick + from;
        }
        throw new FormulaEvaluationException($"No value of the ranges matches random pick {pick}.");
    }

    private static double Clamp(double value) => Math.Min(Math.Max(value, -MaxNumber), MaxNumber);

    private static double DivideByZero(double dividend) => dividend > 0 ? MaxNumber : -MaxNumber;

    private static double TowardZero(double value) => value > 0 ? Math.Floor(value) : Math.Ceiling(value);

    private static bool Truthy(double value) => value != 0 && !double.IsNaN(value);
}
