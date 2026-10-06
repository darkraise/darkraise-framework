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
}
