using System;
using System.Collections.Generic;

namespace Darkraise.Games.SpaceRanger.Quests.Formula;

/// <summary>TGE's formula language, ported from upstream <c>formula/index.ts</c>.</summary>
public static class QuestFormula
{
    /// <summary>Parses a formula; a syntax error comes back as <see cref="FormulaParseResult.Error"/> with the
    /// character position it was found at.</summary>
    public static FormulaParseResult Parse(string text)
    {
        // Each line break becomes one space, so positions still index the original text.
        string flat = text.Replace('\r', ' ').Replace('\n', ' ');
        try
        {
            return new FormulaParseResult(FormulaParser.Parse(new FormulaScanner(flat)), null);
        }
        catch (FormulaSyntaxException ex)
        {
            return new FormulaParseResult(null, new FormulaError(ex.Position, ex.Message));
        }
    }

    /// <summary>Parses and evaluates a formula and rounds the result as upstream's <c>calculate</c> does
    /// (JavaScript <c>Math.round</c>: halves go up).</summary>
    public static double Calculate(string text, IReadOnlyList<double?> parameters, IQuestRandom random)
    {
        var parsed = Parse(text);
        if (parsed.Expression is null)
            throw new FormulaSyntaxException(parsed.Error!.Position, parsed.Error.Message);
        return JsRound(FormulaEvaluator.Evaluate(parsed.Expression, parameters, random));
    }

    internal static double JsRound(double value)
    {
        double floor = Math.Floor(value);
        return value - floor >= 0.5 ? floor + 1 : floor;
    }
}
