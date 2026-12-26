namespace Darkraise.Text.Html.Parsing;

/// <summary>The <see cref="HtmlParserOptions"/> caps a parse reached, as <see cref="Core.HtmlDocument.LimitsHit"/>.</summary>
[Flags]
internal enum HtmlParseLimits
{
    None = 0,
    InputLength = 1,
    Nodes = 2,
    Depth = 4,
    Attributes = 8,
}
