using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;

namespace Darkraise.Css.Syntax;

/// <summary>
/// What a document's style sheets may keep, estimated in a 64-bit process, and the steps of reading them, which a page's
/// meter counts to end a pass that takes too long. Past the most, everything else is left out.
/// </summary>
internal sealed class CssBudget(long most, ISelectorMeter? meter)
{
    // For the sheets as parsed, and again for the rules read from them.
    internal const long MaxBytes = 128L * 1024 * 1024;

    // A rule with its lists; a declaration, or a block or function in a value.
    private const int RuleBytes = 256;
    private const int PartBytes = 128;
    private const int TokenBytes = 16;

    internal long Left => most - Taken;

    internal long Taken { get; private set; }

    internal bool IsSpent { get; private set; }

    internal ISelectorMeter? Meter => meter;

    internal void Step(int count) => meter?.Step(count);

    // False when it no longer fits.
    internal bool Take(long bytes)
    {
        if (IsSpent || bytes > Left)
        {
            IsSpent = true;
            return false;
        }
        Taken += bytes;
        return true;
    }

    // A token, and what the parser makes at it: every rule has a brace or an at-keyword, every declaration a colon.
    internal bool Take(CssToken token)
    {
        meter?.Step(1);
        return Take(
            token.Kind switch
            {
                CssTokenKind.OpenBrace => TokenBytes + RuleBytes,
                CssTokenKind.Colon or CssTokenKind.OpenParenthesis or CssTokenKind.OpenBracket => TokenBytes + PartBytes,
                CssTokenKind.AtKeyword => TokenBytes + RuleBytes + TextBytes(token),
                CssTokenKind.Function => TokenBytes + PartBytes + TextBytes(token),
                CssTokenKind.Ident
                or CssTokenKind.Hash
                or CssTokenKind.String
                or CssTokenKind.Url
                or CssTokenKind.Number
                or CssTokenKind.Percentage
                or CssTokenKind.Dimension
                or CssTokenKind.UnicodeRange => TokenBytes + TextBytes(token),
                _ => TokenBytes,
            }
        );
    }

    private static long TextBytes(CssToken token) => CssMemory.Object + CssMemory.Of(token.Value) + CssMemory.Of(token.Unit);
}

/// <summary>A sheet's text with what it was last parsed into, kept because every change of a sheet builds all the rules again.</summary>
/// <param name="text">The text.</param>
/// <param name="before">What stood in its place: the rules it begins with as well are the same objects.</param>
internal sealed class ParsedSheet(string text, ParsedSheet? before = null)
{
    private StyleSheet? _before = before?._sheet;
    private StyleSheet? _sheet;
    private long _room;

    internal string Text { get; } = text;

    // Reads it within a budget: cut short when it does not fit, and read again when there is more room later.
    internal StyleSheet Read(CssBudget budget)
    {
        if (budget.IsSpent)
        {
            _sheet = null;
            return StyleSheet.LeftOut;
        }
        bool isCut = _sheet is not null && _sheet.LimitHits.HasFlag(CssLimitHits.Memory);
        if (_sheet is not null && _sheet.Bytes <= budget.Left && !(isCut && budget.Left > _room))
        {
            budget.Take(isCut ? budget.Left + 1 : _sheet.Bytes);
            return _sheet;
        }
        _sheet = null;
        _room = budget.Left;
        _sheet = CssParser.ParseStyleSheet(Text, CssLimits.Default, CancellationToken.None, budget);
        if (_before is not null)
            _sheet = Keeping(_before, _sheet, budget.Meter);
        _before = null;
        return _sheet;
    }

    // Scripts add rules to a sheet by writing more text behind it.
    private static StyleSheet Keeping(StyleSheet before, StyleSheet now, ISelectorMeter? meter)
    {
        int count = 0;
        while (count < Math.Min(before.Rules.Count, now.Rules.Count) && Same(before.Rules[count], now.Rules[count], meter))
            count++;
        return count == 0
            ? now
            : new StyleSheet([.. before.Rules.Take(count), .. now.Rules.Skip(count)], now.LimitHits) { Bytes = now.Bytes };
    }

    // Blocks nest no deeper than the parser lets them.
    private static bool Same(CssRule before, CssRule now, ISelectorMeter? meter) =>
        before.Position == now.Position
        && (before, now) switch
        {
            (CssStyleRule a, CssStyleRule b) => CssTokens.Same(a.Prelude, b.Prelude, meter)
                && Same(a.Declarations, b.Declarations, meter)
                && Same(a.Rules, b.Rules, meter),
            (CssAtRule a, CssAtRule b) => (a.Name, a.HasBlock) == (b.Name, b.HasBlock)
                && CssTokens.Same(a.Prelude, b.Prelude, meter)
                && Same(a.Declarations, b.Declarations, meter)
                && Same(a.Rules, b.Rules, meter),
            (CssNestedDeclarations a, CssNestedDeclarations b) => Same(a.Declarations, b.Declarations, meter),
            _ => false,
        };

    private static bool Same(IReadOnlyList<CssRule> before, IReadOnlyList<CssRule> now, ISelectorMeter? meter)
    {
        if (before.Count != now.Count)
            return false;
        for (int i = 0; i < before.Count; i++)
            if (!Same(before[i], now[i], meter))
                return false;
        return true;
    }

    private static bool Same(IReadOnlyList<CssDeclaration> before, IReadOnlyList<CssDeclaration> now, ISelectorMeter? meter)
    {
        if (before.Count != now.Count)
            return false;
        for (int i = 0; i < before.Count; i++)
            if (
                (before[i].Name, before[i].Important, before[i].Position) != (now[i].Name, now[i].Important, now[i].Position)
                || !CssTokens.Same(before[i].Value, now[i].Value, meter)
            )
                return false;
        return true;
    }
}
