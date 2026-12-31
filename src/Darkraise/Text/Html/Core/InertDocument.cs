namespace Darkraise.Text.Html.Core;

/// <summary>A document without a page: nothing in it is loaded, runs or is shown.</summary>
/// <param name="ContentType">Its media type.</param>
/// <param name="Address">The address it says it has.</param>
internal sealed record InertDocument(string ContentType, string Address)
{
    /// <summary>Whether its markup is HTML and not XML, whose names keep their case.</summary>
    public bool IsHtml => ContentType == "text/html";
}
