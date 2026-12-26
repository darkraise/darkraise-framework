using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlTemplateContentTests
{
    [Fact]
    public void The_parser_puts_what_a_template_holds_into_its_content_not_its_children()
    {
        var document = HtmlParser.Parse("<template id=t><p id=p>a</p>b</template>");
        var template = document.GetElementById("t")!;

        Assert.False(template.HasChildNodes);
        Assert.Equal(HtmlNodeType.DocumentFragment, template.TemplateContent!.NodeType);
        Assert.Equal("<p id=\"p\">a</p>b", template.TemplateContent.InnerHtml);
        Assert.Null(document.GetElementById("p"));
    }

    [Fact]
    public void A_template_in_the_head_and_one_in_a_table_hold_their_content()
    {
        var document = HtmlParser.Parse(
            "<head><template id=h><meta id=m></template></head><table><template id=t><tr><td>c</td></tr></template></table>"
        );

        Assert.Equal("<meta id=\"m\">", document.GetElementById("h")!.TemplateContent!.InnerHtml);
        Assert.Equal("<tr><td>c</td></tr>", document.GetElementById("t")!.TemplateContent!.InnerHtml);
    }

    [Fact]
    public void Nested_templates_each_hold_their_own_content()
    {
        var document = HtmlParser.Parse("<template id=o><i>1</i><template id=n><b>2</b></template></template>");
        var outer = document.GetElementById("o")!;
        var inner = (HtmlElement)outer.TemplateContent!.LastChild!;

        Assert.Equal("<b>2</b>", inner.TemplateContent!.InnerHtml);
        Assert.Equal("<i>1</i><template id=\"n\"><b>2</b></template>", outer.TemplateContent.InnerHtml);
    }

    [Fact]
    public void Writing_a_template_writes_its_content()
    {
        const string markup = "<template id=\"t\"><p>a</p></template>";
        var document = HtmlParser.Parse(markup);

        Assert.Equal(markup, document.GetElementById("t")!.OuterHtml);
        Assert.Equal("<p>a</p>", document.GetElementById("t")!.InnerHtml);
    }

    [Fact]
    public void A_template_contributes_no_text()
    {
        var document = HtmlParser.Parse("<div id=d>x<template>hidden</template>y</div>");

        Assert.Equal("xy", document.GetElementById("d")!.InnerText);
    }

    [Fact]
    public void A_deep_clone_copies_the_content_and_a_shallow_one_does_not()
    {
        var document = HtmlParser.Parse("<div id=d><template id=t><p>a</p></template></div>");

        var deep = (HtmlElement)document.GetElementById("d")!.Clone(deep: true);
        var shallow = (HtmlElement)document.GetElementById("t")!.Clone(deep: false);

        var copied = deep.FirstElementChild!;
        Assert.Equal("<p>a</p>", copied.TemplateContent!.InnerHtml);
        Assert.NotSame(document.GetElementById("t")!.TemplateContent!.FirstChild, copied.TemplateContent.FirstChild);
        Assert.False(shallow.TemplateContent!.HasChildNodes);
    }

    [Fact]
    public void Moving_a_template_to_another_document_moves_its_content_too()
    {
        var source = HtmlParser.Parse("<template id=t><p>a</p></template>");
        var target = HtmlParser.Parse("<body></body>");
        var template = source.GetElementById("t")!;

        target.Body!.AppendChild(template);

        Assert.Same(target, template.TemplateContent!.OwnerDocument);
        Assert.Same(target, template.TemplateContent.FirstChild!.OwnerDocument);
    }

    [Fact]
    public void Only_a_template_has_content()
    {
        Assert.Null(new HtmlElement("div").TemplateContent);
    }
}
