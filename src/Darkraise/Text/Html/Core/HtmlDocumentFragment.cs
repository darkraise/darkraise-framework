using System.Text;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// A parentless container of nodes: a <c>template</c> element's content, or the nodes a fragment parse produced.
/// Inserting it into a node moves its children there and leaves it empty.
/// </summary>
internal sealed class HtmlDocumentFragment : HtmlNode
{
    internal HtmlDocumentFragment(HtmlDocument? ownerDocument)
    {
        _ownerDocument = ownerDocument;
    }

    // The caps the parse that made this fragment reached.
    internal HtmlParseLimits LimitsHit { get; init; }

    /// <summary>Whether it is what a <c>template</c> element holds, which goes to another document with it alone.</summary>
    internal bool IsTemplateContent { get; init; }

    public override HtmlNodeType NodeType => HtmlNodeType.DocumentFragment;

    public override string NodeName => "#document-fragment";

    public override string? NodeValue
    {
        get => null;
        set { }
    }

    public override string InnerText
    {
        get
        {
            var text = new StringBuilder();
            foreach (var node in Descendants())
            {
                if (node is HtmlTextNode textNode)
                {
                    text.Append(textNode.Text);
                }
            }

            return text.ToString();
        }
    }

    public override string InnerHtml => HtmlWriter.InnerMarkup(this);

    public override string OuterHtml => HtmlWriter.InnerMarkup(this);

    public override HtmlNode Clone(bool deep = true)
    {
        var clone = new HtmlDocumentFragment(_ownerDocument);
        if (deep)
        {
            for (var child = _firstChild; child is not null; child = child._nextSibling)
            {
                clone.AppendChild(child.Clone(deep: true));
            }
        }

        return clone;
    }
}
