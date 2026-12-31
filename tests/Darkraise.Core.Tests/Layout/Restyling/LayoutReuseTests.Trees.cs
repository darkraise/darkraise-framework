using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Restyling;

// Shadow trees for the random comparison: each has the document's sheet, slots between and around its boxes, and a host whose
// children move from one to the other.
public sealed partial class LayoutReuseTests
{
    private static readonly string[] SlotNames = ["", "", "a", "b"];

    private static bool IsIn(HtmlNode node, HtmlNode around)
    {
        for (HtmlNode? at = node; at is not null; at = FlatTree.ComposedParent(at))
            if (ReferenceEquals(at, around))
                return true;
        return false;
    }

    private static void Attach(Page page, HtmlElement host, Random random)
    {
        var root = new HtmlShadowRoot(host, isOpen: true) { IsManual = random.Next(10) == 0 };
        HtmlElement style = page.Document.CreateElement("style");
        style.AppendChild(
            page.Document.CreateTextNode(
                ((HtmlTextNode)page.Document.QuerySelector("style")!.FirstChild!).Text
                    + $"::slotted(.c1) {{ {Pick(random, Declarations)} }} :host(.c2) {{ {Pick(random, Declarations)} }}"
                    + $"slot {{ {(random.Next(3) == 0 ? Pick(random, Declarations) : "")} }}"
            )
        );
        root.AppendChild(style);
        for (int i = random.Next(1, 4); i > 0; i--)
            root.AppendChild(Make(page.Document, random, 3));
        host.AttachShadow(root);
        for (int i = random.Next(3); i > 0; i--)
            PutSlot(page, root, random);
        foreach (HtmlElement child in host.DescendantElements().ToList())
            if (random.Next(3) == 0)
                child.SetAttribute("slot", Pick(random, SlotNames));
    }

    private static void PutSlot(Page page, HtmlShadowRoot root, Random random)
    {
        HtmlElement slot = page.Document.CreateElement("slot");
        slot.SetAttribute("name", Pick(random, SlotNames));
        if (random.Next(2) == 0)
            slot.AppendChild(Make(page.Document, random, 4));
        HtmlElement[] all = [.. root.DescendantElements().Where(e => Holders.Contains(e.LocalName))];
        HtmlNode parent = all.Length == 0 || random.Next(3) == 0 ? root : Pick(random, all);
        parent.InsertBefore(slot, random.Next(2) == 0 ? parent.FirstChild : null);
    }

    private static string ChangeTree(Page page, HtmlElement one, Random random)
    {
        HtmlShadowRoot[] roots =
        [
            .. FlatTree
                .ComposedDescendants(page.Document.Body!)
                .OfType<HtmlElement>()
                .Select(e => e.ShadowRoot)
                .OfType<HtmlShadowRoot>(),
        ];
        HtmlShadowRoot? root = roots.Length == 0 ? null : Pick(random, roots);
        HtmlElement? slot = root?.DescendantElements().LastOrDefault(HtmlShadowRoot.IsSlot);
        switch (random.Next(8))
        {
            case 0 when one.ShadowRoot is null && HtmlShadowRoot.CanHost(one):
                Attach(page, one, random);
                return $"tree of {one.LocalName}";
            case 1 when root is not null:
                PutSlot(page, root, random);
                return $"slot in {root.Host.LocalName}";
            case 2 when slot is not null:
                slot.ParentNode!.RemoveChild(slot);
                return "slot goes";
            case 3 when slot is not null:
                slot.SetAttribute("name", Pick(random, SlotNames));
                return $"slot is {slot.GetAttributeValue("name")}";
            case 4 when root is { IsManual: true } && slot is not null:
                root.AssignTo(slot, [.. root.Host.ChildNodes.Where(_ => random.Next(2) == 0)], out _);
                page.Styles.SlotsAssigned(root.Host);
                return "slot is given others";
            case 5 or 6 when root is not null:
                root.Host.InsertBefore(Make(page.Document, random, 4), random.Next(2) == 0 ? root.Host.FirstChild : null);
                return $"into the host {root.Host.LocalName}";
            default:
                HtmlElement child = root?.Host.FirstElementChild ?? one;
                child.SetAttribute("slot", Pick(random, SlotNames));
                return $"{child.LocalName} asks for {child.GetAttributeValue("slot")}";
        }
    }

    private static string Written(HtmlNode node) =>
        node switch
        {
            HtmlTextNode text => text.Text,
            HtmlElement { LocalName: "style" } => "<style>",
            HtmlElement element =>
                $"<{element.LocalName}{string.Concat(element.Attributes.Select(a => $" {a.Name}='{a.Value}'"))}>"
                    + (element.ShadowRoot is { } root ? $"<#root>{string.Concat(root.ChildNodes.Select(Written))}</#root>" : "")
                    + $"{string.Concat(node.ChildNodes.Select(Written))}</{element.LocalName}>",
            _ => "",
        };

    // An option takes all the text in it, also what no slot shows.
    [Fact]
    public void A_select_is_as_wide_as_the_text_of_options_that_nothing_shows()
    {
        using var page = new Page("<!DOCTYPE html><select id=s><option id=o>a</option></select><p>x</p>");
        HtmlElement host = page.Document.CreateElement("span");
        host.AppendChild(page.Document.CreateTextNode("some"));
        page["o"].AppendChild(host);
        host.AttachShadow(new HtmlShadowRoot(host, isOpen: true));
        Assert.Null(Difference(page.Again(), page.Whole()));
        ((HtmlTextNode)host.FirstChild!).Text = "words that go on for a while";
        Assert.Null(Difference(page.Again(), page.Whole()));
    }
}
