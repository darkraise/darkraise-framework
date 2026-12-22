namespace Darkraise.Css;

/// <summary>The <see cref="CssLimits"/> caps a parse reached.</summary>
[Flags]
public enum CssLimitHits
{
    /// <summary>No cap was reached.</summary>
    None = 0,

    /// <summary>The sheet was longer than <see cref="CssLimits.MaxSheetLength"/>.</summary>
    SheetLength = 1,

    /// <summary>The sheet held more rules than <see cref="CssLimits.MaxRules"/>.</summary>
    Rules = 2,

    /// <summary>Blocks were nested deeper than <see cref="CssLimits.MaxNesting"/>.</summary>
    Nesting = 4,

    /// <summary>A page's sheets took all the memory they may keep: this one was cut short or left out.</summary>
    Memory = 8,
}
