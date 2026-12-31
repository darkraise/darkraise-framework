using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Extensions;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlMutationHookTests
{
    private sealed class DirtyMarker : IHtmlMutationObserver
    {
        public List<string> Records { get; } = [];

        public HashSet<HtmlNode> Dirty { get; } = new(ReferenceEqualityComparer.Instance);

        public void ChildInserted(HtmlNode parent, HtmlNode child)
        {
            Records.Add($"+{Name(parent)}/{Name(child)}");
            Dirty.Add(parent);
        }

        public void ChildRemoved(HtmlNode parent, HtmlNode child, HtmlNode? previous)
        {
            Records.Add($"-{Name(parent)}/{Name(child)}");
            Dirty.Add(parent);
        }

        public void AttributeChanged(HtmlElement element, string name, string? oldValue)
        {
            Records.Add($"@{Name(element)}.{name}:{oldValue ?? "null"}");
            Dirty.Add(element);
        }

        public void CharacterDataChanged(HtmlNode node, string? oldValue)
        {
            Records.Add($"~{Name(node)}:{oldValue}");
            Dirty.Add(node);
        }

        private static string Name(HtmlNode node) =>
            node switch
            {
                HtmlElement { Id.Length: > 0 } element => element.Id,
                HtmlElement element => element.LocalName,
                HtmlTextNode text => $"'{text.Text}'",
                _ => node.NodeName,
            };
    }

    private static (HtmlDocument Document, DirtyMarker Marker) Observed(string html)
    {
        var document = HtmlParser.Parse(html);
        var marker = new DirtyMarker();
        document.MutationObserver = marker;
        return (document, marker);
    }

    private static HtmlElement ById(HtmlDocument document, string id) => document.GetElementById(id)!;

    [Fact]
    public void Parsing_reports_nothing_and_a_document_without_an_observer_changes_silently()
    {
        var document = HtmlParser.Parse("<div id=a>x</div>");

        ById(document, "a").SetAttribute("title", "t");
        ById(document, "a").AppendChild(document.CreateElement("p"));

        Assert.Null(document.MutationObserver);
    }

    [Fact]
    public void AppendChild_marks_the_parent()
    {
        var (document, marker) = Observed("<div id=a></div>");
        var p = document.CreateElement("p");

        ById(document, "a").AppendChild(p);

        Assert.Equal(["+a/p"], marker.Records);
        Assert.Contains(ById(document, "a"), marker.Dirty);
    }

    [Fact]
    public void InsertBefore_marks_the_parent()
    {
        var (document, marker) = Observed("<div id=a><b id=b></b></div>");

        ById(document, "a").InsertBefore(document.CreateElement("i"), ById(document, "b"));

        Assert.Equal(["+a/i"], marker.Records);
    }

    [Fact]
    public void InsertBefore_with_no_reference_appends_and_marks_the_parent()
    {
        var (document, marker) = Observed("<div id=a></div>");

        ById(document, "a").InsertBefore(document.CreateElement("i"), null);

        Assert.Equal(["+a/i"], marker.Records);
    }

    [Fact]
    public void RemoveChild_marks_the_parent()
    {
        var (document, marker) = Observed("<div id=a><b id=b></b></div>");

        ById(document, "a").RemoveChild(ById(document, "b"));

        Assert.Equal(["-a/b"], marker.Records);
    }

    [Fact]
    public void ReplaceChild_marks_the_insertion_and_the_removal()
    {
        var (document, marker) = Observed("<div id=a><b id=b></b></div>");

        ById(document, "a").ReplaceChild(document.CreateElement("i"), ById(document, "b"));

        Assert.Equal(["+a/i", "-a/b"], marker.Records);
    }

    [Fact]
    public void Moving_a_node_marks_its_old_and_its_new_parent()
    {
        var (document, marker) = Observed("<div id=a><b id=b></b></div><div id=c></div>");

        ById(document, "c").AppendChild(ById(document, "b"));

        Assert.Equal(["-a/b", "+c/b"], marker.Records);
    }

    [Fact]
    public void Inserting_a_fragment_marks_each_moved_child()
    {
        var (document, marker) = Observed("<div id=a></div>");
        var fragment = HtmlParser.ParseFragmentInto("<b>1</b><i>2</i>", ById(document, "a"));
        marker.Records.Clear();

        ById(document, "a").AppendChild(fragment);

        Assert.Equal(["-#document-fragment/b", "+a/b", "-#document-fragment/i", "+a/i"], marker.Records);
    }

    [Fact]
    public void SetAttribute_reports_an_added_attribute_with_no_old_value()
    {
        var (document, marker) = Observed("<div id=a></div>");

        ById(document, "a").SetAttribute("title", "t");

        Assert.Equal(["@a.title:null"], marker.Records);
    }

    [Fact]
    public void SetAttribute_reports_a_changed_attribute_with_its_old_value()
    {
        var (document, marker) = Observed("<div id=a title=old></div>");

        ById(document, "a").SetAttribute("title", "new");

        Assert.Equal(["@a.title:old"], marker.Records);
    }

    [Fact]
    public void The_Id_and_ClassName_setters_report_their_attributes()
    {
        var (document, marker) = Observed("<div id=a class=x></div>");
        var element = ById(document, "a");

        element.ClassName = "y";
        element.Id = "b";

        Assert.Equal(["@a.class:x", "@b.id:a"], marker.Records);
    }

    [Fact]
    public void RemoveAttribute_reports_the_removed_value_and_nothing_for_an_absent_attribute()
    {
        var (document, marker) = Observed("<div id=a title=t></div>");

        ById(document, "a").RemoveAttribute("title");
        ById(document, "a").RemoveAttribute("lang");

        Assert.Equal(["@a.title:t"], marker.Records);
    }

    [Fact]
    public void An_attribute_node_reports_through_its_element()
    {
        var (document, marker) = Observed("<div id=a title=t></div>");
        var attribute = ById(document, "a").GetAttributeNode("title")!;

        attribute.Value = "u";
        attribute.NodeValue = "v";

        Assert.Equal(["@a.title:t", "@a.title:u"], marker.Records);
    }

    [Fact]
    public void A_removed_attribute_node_no_longer_reports()
    {
        var (document, marker) = Observed("<div id=a title=t></div>");
        var attribute = ById(document, "a").GetAttributeNode("title")!;
        ById(document, "a").RemoveAttribute("title");
        marker.Records.Clear();

        attribute.Value = "u";

        Assert.Empty(marker.Records);
    }

    [Fact]
    public void Text_and_NodeValue_of_a_text_node_mark_it()
    {
        var (document, marker) = Observed("<p id=a>x</p>");
        var text = (HtmlTextNode)ById(document, "a").FirstChild!;

        text.Text = "y";
        text.NodeValue = "z";

        Assert.Equal(["~'y':x", "~'z':y"], marker.Records);
        Assert.Contains(text, marker.Dirty);
    }

    [Fact]
    public void Data_and_NodeValue_of_a_comment_mark_it()
    {
        var (document, marker) = Observed("<p id=a><!--x--></p>");
        var comment = (HtmlComment)ById(document, "a").FirstChild!;

        comment.Data = "y";
        comment.NodeValue = "z";

        Assert.Equal(["~#comment:x", "~#comment:y"], marker.Records);
    }

    [Fact]
    public void Each_field_of_a_doctype_marks_it()
    {
        var (document, marker) = Observed("<!DOCTYPE html><p>x</p>");
        var doctype = document.DocumentType!;

        doctype.Name = "x";
        doctype.PublicId = "p";
        doctype.SystemId = "s";

        Assert.Equal(["~x:html", "~x:", "~x:"], marker.Records);
    }

    [Fact]
    public void Appending_to_the_document_marks_the_document()
    {
        var (document, marker) = Observed("<p>x</p>");

        document.AppendChild(document.CreateComment("c"));

        Assert.Equal(["+#document/#comment"], marker.Records);
    }

    [Fact]
    public void A_detached_node_the_document_created_still_reports()
    {
        var (document, marker) = Observed("<p>x</p>");
        var div = document.CreateElement("div");

        div.SetAttribute("id", "d");
        div.AppendChild(document.CreateTextNode("t"));

        Assert.Equal(["@d.id:null", "+d/'t'"], marker.Records);
    }

    [Fact]
    public void A_change_inside_template_content_reports()
    {
        var (document, marker) = Observed("<template id=t><p id=p>x</p></template>");
        var content = ById(document, "t").TemplateContent!;
        var p = (HtmlElement)content.FirstChild!;

        p.SetAttribute("title", "t");

        Assert.Equal(["@p.title:null"], marker.Records);
    }

    [Fact]
    public void The_element_extensions_report_through_the_members_they_call()
    {
        var (document, marker) = Observed("<div id=a><b id=b></b></div>");
        var a = ById(document, "a");
        var b = ById(document, "b");

        a.AddClass("x");
        a.Data("k", "v");
        a.Attr("lang", "en");
        var span = document.CreateElement("span");
        b.Wrap(span);
        span.Unwrap();
        b.ReplaceWith(document.CreateElement("i"));
        a.Text("t");
        a.Empty();
        a.Remove();

        Assert.Equal(
            [
                "@a.class:null",
                "@a.data-k:null",
                "@a.lang:null",
                "+a/span",
                "-a/b",
                "+span/b",
                "-span/b",
                "+a/b",
                "-a/span",
                "+a/i",
                "-a/b",
                "-a/i",
                "+a/'t'",
                "-a/'t'",
                "-body/a",
            ],
            marker.Records
        );
    }

    [Fact]
    public void The_data_slot_holds_what_the_runtime_puts_there_and_a_clone_starts_empty()
    {
        var document = HtmlParser.Parse("<div id=a></div>");
        var element = ById(document, "a");
        var data = new object();

        element.RuntimeData = data;
        var clone = (HtmlElement)element.Clone(deep: true);

        Assert.Same(data, element.RuntimeData);
        Assert.Null(clone.RuntimeData);
    }
}
