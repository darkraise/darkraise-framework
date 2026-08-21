namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

/// <summary>
/// Which of two observed RScript writer generations produced a given <c>.rson</c> file. Both agree on
/// everything except how much whitespace pads a scalar value after its key's colon (and, as a
/// consequence, how a bare, non-object array element like a script object's "Code" line is indented);
/// structural indentation, trailing-comma rules, and category ordering are identical either way. A
/// sweep of the 117-file mod corpus, counted only on lines where the two rules actually disagree
/// (a scalar value at nesting depth greater than the top-level header), found 89 files using
/// <see cref="FlatTwo"/> and 28 using <see cref="IndentEqual"/>, with no file mixing the two — so this
/// is a per-file, not a per-line, property.
/// </summary>
public enum RsonNumberPadding
{
    /// <summary>Every scalar value (string, number, or boolean) is padded by exactly 2 spaces after
    /// its key's colon, regardless of nesting depth. The majority convention (89 of 117 corpus
    /// files). A bare array element (a "Code" line) is indented 4 spaces deeper than its array's own
    /// bracket, rather than the usual 2.</summary>
    FlatTwo,

    /// <summary>String and boolean values follow their key's colon immediately; numeric values are
    /// padded by a number of spaces equal to the line's own indent. The minority convention (28 of
    /// 117 corpus files, including the first fixture this writer was built against). A bare array
    /// element is written with no leading indent at all, flush against column 0.</summary>
    IndentEqual,
}
