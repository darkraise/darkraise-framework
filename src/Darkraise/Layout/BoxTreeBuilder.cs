using System.Text;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Layout;

/// <summary>Builds the box tree of a styled document (CSS Display 3 §2, CSS 2.1 §9.2).</summary>
internal sealed class BoxTreeBuilder(StyleEngine styles)
{
    // Elements drawn by layout rather than by their children: replaced elements and form fields.
    private static readonly HashSet<string> Replaced = new(StringComparer.Ordinal)
    {
        "img",
        "svg",
        "video",
        "canvas",
        "iframe",
        "object",
        "embed",
        "input",
        "select",
        "textarea",
        "audio",
        "progress",
        "meter",
    };

    private readonly bool _hasBefore = styles.Rules.PseudoRules(CssPseudoElement.Before).Count > 0;
    private readonly bool _hasAfter = styles.Rules.PseudoRules(CssPseudoElement.After).Count > 0;

    internal LayoutBox? Build(HtmlDocument document)
    {
        styles.Update();
        if (document.DocumentElement is not { } root || styles.StyleOf(root) is not { } style)
            return null;
        if (style.Keyword(BoxStyles.Display) == "none")
            return null;
        var box = new LayoutBox(BoxKind.Block, style, root);
        AddChildren(root, style, box, Propagate([], style, box.Kind));
        FixChildren(box);
        return box;
    }

    // The decorating boxes a box's descendants see: an atomic inline starts afresh (CSS Text Decoration 3 §2.1).
    private static IReadOnlyList<ComputedStyle> Propagate(IReadOnlyList<ComputedStyle> outer, ComputedStyle style, BoxKind kind)
    {
        IReadOnlyList<ComputedStyle> start = kind == BoxKind.Atomic ? [] : outer;
        return style.HasTextDecoration() ? [.. start, style] : start;
    }

    private void AddChildren(HtmlElement element, ComputedStyle style, LayoutBox into, IReadOnlyList<ComputedStyle> decorations)
    {
        if (_hasBefore)
            AddGenerated(element, "::before", into, decorations);
        for (HtmlNode? node = element.FirstChild; node is not null; node = node.NextSibling)
        {
            switch (node)
            {
                case HtmlTextNode text when text.Text.Length > 0:
                    into.Children.Add(
                        new LayoutBox(BoxKind.Text, style, null)
                        {
                            Node = text,
                            Text = text.Text,
                            Decorations = decorations,
                        }
                    );
                    break;
                case HtmlElement child:
                    AddElement(child, into, decorations);
                    break;
            }
        }
        if (_hasAfter)
            AddGenerated(element, "::after", into, decorations);
    }

    private void AddElement(HtmlElement element, LayoutBox into, IReadOnlyList<ComputedStyle> decorations)
    {
        if (styles.StyleOf(element) is not { } style)
            return;
        string display = style.Keyword(BoxStyles.Display);
        if (display == "none")
            return;
        if (display == "contents")
        {
            AddChildren(element, style, into, decorations);
            return;
        }
        string name = element.LocalName;
        if (name == "br")
        {
            into.Children.Add(new LayoutBox(BoxKind.LineBreak, style, element));
            return;
        }
        // A word break opportunity has no box of its own (getClientRects() is empty in Chrome).
        if (name == "wbr")
        {
            into.Children.Add(new LayoutBox(BoxKind.Text, style, null) { Text = "\u200B" });
            return;
        }
        bool replaced = Replaced.Contains(name);
        BoxKind kind = KindOf(display, replaced);
        var box = new LayoutBox(kind, style, element);
        into.Children.Add(box);
        if (replaced)
            return;
        AddChildren(element, style, box, Propagate(decorations, style, kind));
        if (kind != BoxKind.Inline)
            FixChildren(box);
    }

    private static BoxKind KindOf(string display, bool replaced) =>
        display switch
        {
            "inline" => replaced ? BoxKind.Atomic : BoxKind.Inline,
            "inline-block" or "inline-flex" or "inline-grid" or "inline-table" or "-webkit-inline-box" => BoxKind.Atomic,
            _ => BoxKind.Block,
        };

    private void AddGenerated(HtmlElement element, string pseudo, LayoutBox into, IReadOnlyList<ComputedStyle> decorations)
    {
        ComputedStyle style = styles.GetComputedStyle(element, pseudo);
        string display = style.Keyword(BoxStyles.Display);
        if (display is "none" || ContentText(style) is not { } text)
            return;
        BoxKind kind = KindOf(display == "contents" ? "inline" : display, replaced: false);
        var box = new LayoutBox(kind, style, null);
        IReadOnlyList<ComputedStyle> inner = Propagate(decorations, style, kind);
        if (text.Length > 0)
            box.Children.Add(new LayoutBox(BoxKind.Text, style, null) { Text = text, Decorations = inner });
        if (kind != BoxKind.Inline)
            box.ChildrenInline = true;
        into.Children.Add(box);
    }

    // The text a ::before or ::after shows; null when it generates no box.
    private static string? ContentText(ComputedStyle style)
    {
        if (style.Get(BoxStyles.Content) is not CssValueList list)
            return null;
        if (list.Separator == CssSeparator.Slash)
            list = (CssValueList)list.Items[0];
        var text = new StringBuilder();
        foreach (CssValue item in list.Items)
        {
            text.Append(
                item switch
                {
                    CssString s => s.Text,
                    CssKeyword { Name: "open-quote" } => "\u201C",
                    CssKeyword { Name: "close-quote" } => "\u201D",
                    _ => "",
                }
            );
        }
        return text.ToString();
    }

    // A block container holds either block-level boxes alone or inline-level boxes alone: runs of inline-level boxes
    // among block-level ones go into anonymous blocks, and runs of collapsible white space among them go away.
    private static void FixChildren(LayoutBox box)
    {
        bool anyBlock = false;
        bool anyInline = false;
        foreach (LayoutBox child in box.Children)
        {
            anyBlock |= child.IsBlockLevel;
            anyInline |= child.IsInlineLevel;
        }
        if (!anyBlock)
        {
            box.ChildrenInline = anyInline;
            return;
        }
        if (!anyInline)
            return;
        var children = new List<LayoutBox>(box.Children);
        box.Children.Clear();
        LayoutBox? run = null;
        foreach (LayoutBox child in children)
        {
            if (child.IsBlockLevel)
            {
                Close(box, ref run);
                box.Children.Add(child);
                continue;
            }
            run ??= new LayoutBox(BoxKind.Block, box.Style, null) { IsAnonymous = true, ChildrenInline = true };
            run.Children.Add(child);
        }
        Close(box, ref run);
    }

    private static void Close(LayoutBox parent, ref LayoutBox? run)
    {
        if (run is not null && !run.Children.TrueForAll(IsCollapsibleWhiteSpace))
            parent.Children.Add(run);
        run = null;
    }

    private static bool IsCollapsibleWhiteSpace(LayoutBox box) =>
        box.Kind == BoxKind.Text
        && box.Style.Keyword(BoxStyles.WhiteSpace) is "normal" or "nowrap"
        && box.Text.AsSpan().IndexOfAnyExcept(" \t\n\r\f") < 0;
}
