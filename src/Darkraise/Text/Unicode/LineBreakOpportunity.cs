namespace Darkraise.Text.Unicode;

/// <summary>A position where a line may, or must, end (UAX #14).</summary>
/// <param name="Index">The UTF-16 code-unit index of the first code unit after the break; the text's length for the
/// break at its end.</param>
/// <param name="Mandatory">Whether the line must end here: after a hard line break (BK, CR, LF, NL, rules LB4 and LB5)
/// and at the end of the text (rule LB3).</param>
public readonly record struct LineBreakOpportunity(int Index, bool Mandatory);
