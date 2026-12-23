using System.Globalization;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Tables (HTML §4.9): the rows of a table and its sections, the cells of a row, and the members that add and remove them.
internal sealed partial class DomBindings
{
    // In the order a table lists its rows.
    private static readonly string[] RowGroups = ["thead", "tbody", "tfoot"];

    private void AddTableTypes()
    {
        AddTable(ElementType("HTMLTableElement", "table"));
        AddSection(ElementType("HTMLTableSectionElement", "thead", "tbody", "tfoot"));
        AddRow(ElementType("HTMLTableRowElement", "tr"));
        JsObject cell = ElementType("HTMLTableCellElement", "td", "th");
        Getter(
            cell,
            "cellIndex",
            static (realm, self, _) =>
                ElementThis(self) is { ParentElement: { LocalName: "tr" } row } own ? IndexIn(Of(realm).CellsOf(row), own) : -1
        );
        BoundedNumber(cell, "colSpan", 1, 1, 1000);
        BoundedNumber(cell, "rowSpan", 1, 0, 65534);
        ElementType("HTMLTableCaptionElement", "caption");
    }

    // A number an attribute holds within bounds: outside them it is the nearest, and the fallback without one.
    private void BoundedNumber(JsObject p, string name, int fallback, int least, int most)
    {
        string attribute = name.ToLowerInvariant();
        Getter(
            p,
            name,
            (_, self, _) =>
                LeadingInteger(ElementThis(self).GetAttributeValue(attribute)) is { } number
                    ? Math.Clamp(number, least, most)
                    : fallback,
            (realm, self, arguments) => SetUnsigned(realm, ElementThis(self), attribute, arguments, fallback)
        );
    }

    // A number above zero an attribute holds; without one, the fallback.
    private void PositiveNumber(JsObject p, string name, int fallback) =>
        Getter(
            p,
            name,
            (_, self, _) => LeadingInteger(ElementThis(self).GetAttributeValue(name)) is > 0 and var number ? number : fallback,
            (realm, self, arguments) =>
            {
                HtmlElement element = ElementThis(self);
                if (element.LocalName == "input" && Operations.ToUint32(Operations.ToNumber(realm, Argument(arguments, 0))) == 0)
                    throw realm.DomException(
                        "IndexSizeError",
                        $"Failed to set the '{name}' property on 'HTMLInputElement': The value provided is 0, which is an invalid size."
                    );
                return SetUnsigned(realm, element, name, arguments, fallback);
            }
        );

    private static JsValue SetUnsigned(
        Realm realm,
        HtmlElement element,
        string attribute,
        ReadOnlySpan<JsValue> arguments,
        int fallback
    )
    {
        uint number = Operations.ToUint32(Operations.ToNumber(realm, Argument(arguments, 0)));
        SetAttribute(
            element,
            attribute,
            (number > int.MaxValue ? (uint)fallback : number).ToString(CultureInfo.InvariantCulture)
        );
        return JsValue.Undefined;
    }

    // HTML's rules for parsing non-negative integers: what follows the digits does not matter.
    private static int? LeadingInteger(string? text)
    {
        ReadOnlySpan<char> digits = text.AsSpan().TrimStart(AsciiWhitespace);
        if (digits is ['+', ..])
            digits = digits[1..];
        int length = digits.IndexOfAnyExceptInRange('0', '9');
        if (length >= 0)
            digits = digits[..length];
        if (digits.IsEmpty)
            return null;
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : int.MaxValue;
    }

    private static bool IsSection(HtmlNode? node) => node is HtmlElement { LocalName: "thead" or "tbody" or "tfoot" };

    private static List<HtmlNode> ChildrenNamed(HtmlNode parent, string name) =>
        ChildList(parent).FindAll(child => child is HtmlElement element && element.LocalName == name);

    private static HtmlElement? FirstNamed(HtmlNode parent, string name)
    {
        Heap.Step(parent.ChildCount);
        return (HtmlElement?)parent.ChildNodes.FirstOrDefault(child => child is HtmlElement element && element.LocalName == name);
    }

    // A live list of an element's own, kept with it.
    private DomList Own(HtmlElement element, string name, Func<HtmlNode, List<HtmlNode>> collect)
    {
        Wrap(element);
        return WrapperOf(element)!.List(name, node => Collection(node.Node, collect, () => ElementVersion));
    }

    private DomList CellsOf(HtmlElement row) =>
        Own(row, "cells", static r => ChildList(r).FindAll(c => c is HtmlElement { LocalName: "td" or "th" }));

    // The rows of a table's heads, then of its bodies and its own, then of its feet; a section's are its children.
    private DomList RowsOf(HtmlElement element) =>
        Own(
            element,
            "rows",
            static node =>
            {
                if (IsSection(node))
                    return ChildrenNamed(node, "tr");
                List<HtmlNode> children = ChildList(node);
                var rows = new List<HtmlNode>();
                foreach (string part in RowGroups)
                foreach (HtmlNode child in children)
                    if (child is HtmlElement { LocalName: var name })
                        if (name == part)
                            rows.AddRange(ChildrenNamed(child, "tr"));
                        else if (name == "tr" && part == "tbody")
                            rows.Add(child);
                return rows;
            }
        );

    private static int IndexIn(DomList list, HtmlElement element)
    {
        Heap.Step(1 + (list.Items.Count >> 4));
        return list.Items.IndexOf(element);
    }

    private HtmlElement NewElement(string name)
    {
        HtmlElement element = Document.CreateElement(name);
        Heap.Allocate(SizeOf(element));
        return element;
    }

    private static int Index(Realm realm, ReadOnlySpan<JsValue> arguments) =>
        Argument(arguments, 0) is { IsUndefined: false } given ? Operations.ToInt32(Operations.ToNumber(realm, given)) : -1;

    private void AddTable(JsObject p)
    {
        Getter(p, "rows", static (realm, self, _) => Of(realm).RowsOf(ElementThis(self)).AsValue());
        Getter(
            p,
            "tBodies",
            static (realm, self, _) =>
                Of(realm).Own(ElementThis(self), "tBodies", static table => ChildrenNamed(table, "tbody")).AsValue()
        );
        AddPart(p, "caption", "Caption", "caption");
        AddPart(p, "tHead", "THead", "thead");
        AddPart(p, "tFoot", "TFoot", "tfoot");
        Method(
            p,
            "createTBody",
            0,
            static (realm, self, _) =>
            {
                HtmlElement table = ElementThis(self);
                HtmlElement body = Of(realm).NewElement("tbody");
                table.InsertBefore(body, ChildrenNamed(table, "tbody") is [.., var last] ? last.NextSibling : null);
                return Of(realm).Wrap(body);
            }
        );
        Method(
            p,
            "insertRow",
            0,
            static (realm, self, arguments) =>
            {
                HtmlElement table = ElementThis(self);
                DomBindings dom = Of(realm);
                int index = Index(realm, arguments);
                List<HtmlNode> rows = dom.RowsOf(table).Items;
                dom.CheckRow(index, rows.Count, "insertRow");
                HtmlElement row = dom.NewElement("tr");
                if (index >= 0 && index < rows.Count)
                    rows[index].ParentNode!.InsertBefore(row, rows[index]);
                else if (rows.Count > 0)
                    rows[^1].ParentNode!.AppendChild(row);
                else
                {
                    HtmlNode? body = ChildrenNamed(table, "tbody").LastOrDefault();
                    (body ?? table.AppendChild(dom.NewElement("tbody"))).AppendChild(row);
                }
                return dom.Wrap(row);
            }
        );
        Method(
            p,
            "deleteRow",
            1,
            static (realm, self, arguments) =>
            {
                HtmlElement table = ElementThis(self);
                RequireArguments(arguments, 1, "deleteRow", "HTMLTableElement");
                DomBindings dom = Of(realm);
                int index = Operations.ToInt32(Operations.ToNumber(realm, arguments[0]));
                List<HtmlNode> rows = dom.RowsOf(table).Items;
                dom.CheckRow(index, rows.Count - 1, "deleteRow", rows.Count);
                HtmlNode? row = index < 0 ? rows.LastOrDefault() : rows[index];
                row?.ParentNode!.RemoveChild(row);
                return JsValue.Undefined;
            }
        );
    }

    private void CheckRow(int index, int most, string method, int? count = null)
    {
        if (index < -1)
            throw Error(
                "IndexSizeError",
                method,
                "HTMLTableElement",
                string.Create(CultureInfo.InvariantCulture, $"The index provided ({index}) is less than -1.")
            );
        if (index >= 0 && index > most)
            throw Error(
                "IndexSizeError",
                method,
                "HTMLTableElement",
                $"The index provided ({index}) is greater than the number of rows in the table ({count ?? most})."
            );
    }

    // A caption, head or foot, of which a table has one: made where it belongs unless there is one, replaced and removed.
    private void AddPart(JsObject p, string member, string name, string tag)
    {
        Getter(
            p,
            member,
            (realm, self, _) => Of(realm).Wrap(FirstNamed(ElementThis(self), tag)),
            (realm, self, arguments) =>
            {
                HtmlElement table = ElementThis(self);
                JsValue value = Argument(arguments, 0);
                HtmlElement? part = null;
                if (!value.IsNull && !value.IsUndefined)
                {
                    part = (value.ObjectOrNull as DomNode)?.Node as HtmlElement;
                    if (tag == "caption" ? part?.LocalName != tag : !IsSection(part))
                        throw JsException.Type(
                            $"Failed to set the '{member}' property on 'HTMLTableElement': Failed to convert value to '{(tag == "caption" ? "HTMLTableCaptionElement" : "HTMLTableSectionElement")}'."
                        );
                    if (part!.LocalName != tag)
                        throw realm.DomException(
                            "HierarchyRequestError",
                            $"Failed to set the '{member}' property on 'HTMLTableElement': Not a {tag} element."
                        );
                }
                if (FirstNamed(table, tag) is { } known)
                    table.RemoveChild(known);
                if (part is not null)
                {
                    Of(realm).CheckInsertion(table, part, null, "insertBefore", "Node");
                    InsertPart(table, part);
                }
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "create" + name,
            0,
            (realm, self, _) =>
            {
                HtmlElement table = ElementThis(self);
                DomBindings dom = Of(realm);
                if (FirstNamed(table, tag) is { } known)
                    return dom.Wrap(known);
                HtmlElement part = dom.NewElement(tag);
                InsertPart(table, part);
                return dom.Wrap(part);
            }
        );
        Method(
            p,
            "delete" + name,
            0,
            (_, self, _) =>
            {
                HtmlElement table = ElementThis(self);
                if (FirstNamed(table, tag) is { } known)
                    table.RemoveChild(known);
                return JsValue.Undefined;
            }
        );
    }

    private static void InsertPart(HtmlElement table, HtmlElement part)
    {
        // A part of this table that moves is not what it goes before.
        part.ParentNode?.RemoveChild(part);
        table.InsertBefore(
            part,
            part.LocalName switch
            {
                "caption" => table.FirstChild,
                "thead" => ChildList(table).Find(c => c is HtmlElement { LocalName: not ("caption" or "colgroup") }),
                _ => null,
            }
        );
    }

    private void AddSection(JsObject p)
    {
        Getter(p, "rows", static (realm, self, _) => Of(realm).RowsOf(ElementThis(self)).AsValue());
        AddEditing(p, "HTMLTableSectionElement", "Row", "tr", static (dom, e) => dom.RowsOf(e));
    }

    private void AddRow(JsObject p)
    {
        Getter(p, "cells", static (realm, self, _) => Of(realm).CellsOf(ElementThis(self)).AsValue());
        Getter(
            p,
            "rowIndex",
            static (realm, self, _) =>
            {
                HtmlElement row = ElementThis(self);
                HtmlElement? table = IsSection(row.ParentNode) ? row.ParentElement!.ParentElement : row.ParentElement;
                return table is { LocalName: "table" } ? IndexIn(Of(realm).RowsOf(table), row) : -1;
            }
        );
        Getter(
            p,
            "sectionRowIndex",
            static (realm, self, _) =>
                ElementThis(self) is { ParentElement: { LocalName: "thead" or "tbody" or "tfoot" or "table" } parent } row
                    ? IndexIn(Of(realm).RowsOf(parent), row)
                    : -1
        );
        AddEditing(p, "HTMLTableRowElement", "Cell", "td", static (dom, e) => dom.CellsOf(e));
    }

    // insertRow and deleteRow of a section, insertCell and deleteCell of a row.
    private void AddEditing(JsObject p, string type, string name, string tag, Func<DomBindings, HtmlElement, DomList> itemsOf)
    {
        bool isSection = name == "Row";
        Method(
            p,
            "insert" + name,
            0,
            (realm, self, arguments) =>
            {
                HtmlElement parent = ElementThis(self);
                DomBindings dom = Of(realm);
                int index = Index(realm, arguments);
                List<HtmlNode> items = itemsOf(dom, parent).Items;
                if (index < -1 || index > items.Count)
                    throw OutOfRange(dom, "insert" + name, index, $"[-1, {items.Count}]");
                HtmlElement added = dom.NewElement(tag);
                parent.InsertBefore(added, index >= 0 && index < items.Count ? items[index] : null);
                return dom.Wrap(added);
            }
        );
        Method(
            p,
            "delete" + name,
            1,
            (realm, self, arguments) =>
            {
                HtmlElement parent = ElementThis(self);
                RequireArguments(arguments, 1, "delete" + name, type);
                DomBindings dom = Of(realm);
                int index = Operations.ToInt32(Operations.ToNumber(realm, arguments[0]));
                List<HtmlNode> items = itemsOf(dom, parent).Items;
                if (index == -1)
                    index = items.Count - 1;
                else if (index < 0 || index >= items.Count)
                    throw OutOfRange(dom, "delete" + name, index, isSection ? $"[-1, {items.Count}]" : $"[0, {items.Count})");
                if (index >= 0)
                    parent.RemoveChild(items[index]);
                return JsValue.Undefined;
            }
        );

        JsException OutOfRange(DomBindings dom, string method, int index, string range) =>
            dom.Error(
                "IndexSizeError",
                method,
                type,
                // Chrome's message for a section has no parenthesis after the index.
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{(isSection ? "The provided index" : "The value provided")} ({index}{(isSection ? "" : ")")} is outside the range {range}."
                )
            );
    }
}
