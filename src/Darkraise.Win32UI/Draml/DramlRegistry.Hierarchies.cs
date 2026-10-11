namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Controls;

public static partial class DramlRegistry
{
    // Recursive item models: a self-recursive <Node>/<Item> schema (children of the item repeat the
    // item's own name) via DramlChildHandler.allowsNestedItems + DramlChildContext.Items<T>.
    private static void RegisterHierarchies()
    {
        RegisterElement(
            "TreeView",
            () => new TreeView(),
            new Dictionary<string, DramlSetter>
            {
                ["ShowCheckBoxes"] = DramlSetter.Bool((c, v) => ((TreeView)c).ShowCheckBoxes = v),
                ["ShowIndentGuides"] = DramlSetter.Bool((c, v) => ((TreeView)c).ShowIndentGuides = v),
                ["ShowBorder"] = DramlSetter.Bool((c, v) => ((TreeView)c).ShowBorder = v),
                ["IndentSize"] = DramlSetter.WholeNumber((c, v) => ((TreeView)c).IndentSize = v),
                ["SelectionStyle"] = DramlSetter.Enum<TreeSelectionStyle>((c, v) => ((TreeView)c).SelectionStyle = v),
                ["SelectionVariant"] = DramlSetter.Enum<SemanticVariant>((c, v) => ((TreeView)c).SelectionVariant = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Node"] = new(
                    ["Text", "Icon", "IsExpanded", "IsChecked"],
                    allowsContent: false,
                    (c, ctx) =>
                    {
                        var tree = (TreeView)c;
                        tree.Nodes.Add(BuildTreeNode(ctx));
                        tree.RefreshNodes();
                    },
                    allowsNestedItems: true
                ),
            }
        );

        RegisterElement(
            "Menu",
            () => new Menu(),
            // The Item* knobs other than ItemStyle target int?/Color? overrides: an absent attribute leaves
            // the null "use the theme" default, and a present one always names a concrete value, so no null
            // literal is needed.
            new Dictionary<string, DramlSetter>
            {
                ["ShowChrome"] = DramlSetter.Bool((c, v) => ((Menu)c).ShowChrome = v),
                ["BackgroundColor"] = DramlSetter.Color((c, v) => ((Menu)c).BackgroundColor = v),
                ["ItemPadding"] = DramlSetter.WholeNumber((c, v) => ((Menu)c).ItemPadding = v),
                ["ItemCornerRadius"] = DramlSetter.WholeNumber((c, v) => ((Menu)c).ItemCornerRadius = v),
                ["ItemHoverFill"] = DramlSetter.Color((c, v) => ((Menu)c).ItemHoverFill = v),
                ["ItemOpenFill"] = DramlSetter.Color((c, v) => ((Menu)c).ItemOpenFill = v),
                ["ItemStyle"] = DramlSetter.Enum<MenuItemStyle>((c, v) => ((Menu)c).ItemStyle = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Item"] = new(
                    ["Text", "Icon", "ShortcutText", "IsSeparator", "IsEnabled", "IsChecked", "Variant", "Command"],
                    allowsContent: false,
                    (c, ctx) => ((Menu)c).Items.Add(BuildMenuItem(ctx)),
                    allowsNestedItems: true
                ),
            }
        );

        RegisterElement(
            "CascadeSelect",
            () => new CascadeSelect(),
            new Dictionary<string, DramlSetter>
            {
                ["Placeholder"] = DramlSetter.Text((c, v) => ((CascadeSelect)c).Placeholder = v),
                ["AllowBranchSelection"] = DramlSetter.Bool((c, v) => ((CascadeSelect)c).AllowBranchSelection = v),
            },
            children: new Dictionary<string, DramlChildHandler>
            {
                ["Node"] = new(
                    ["Text", "HasLazyChildren"],
                    allowsContent: false,
                    (c, ctx) => ((CascadeSelect)c).Roots.Add(BuildCascadeNode(ctx)),
                    allowsNestedItems: true
                ),
            }
        );
    }

    private static TreeNode BuildTreeNode(DramlChildContext ctx)
    {
        var node = new TreeNode { Text = ctx.Require("Text") };
        if (ctx.EnumAttribute<IconKind>("Icon") is { } icon)
            node.Icon = icon;
        if (ctx.BoolAttribute("IsExpanded") is { } expanded)
            node.IsExpanded = expanded;
        if (ctx.BoolAttribute("IsChecked") is { } isChecked)
            node.IsChecked = isChecked;
        node.Children.AddRange(ctx.Items(BuildTreeNode));
        return node;
    }

    private static MenuItem BuildMenuItem(DramlChildContext ctx)
    {
        var children = ctx.Items(BuildMenuItem);
        if (ctx.BoolAttribute("IsSeparator") == true)
            return children.Count == 0
                ? MenuItem.Separator()
                : throw new FormatException("a separator <Item> cannot contain nested items");

        var item = new MenuItem { Text = ctx.Require("Text"), Command = ctx.CommandAttribute() };
        if (ctx.EnumAttribute<IconKind>("Icon") is { } icon)
            item.Icon = icon;
        if (ctx.Attribute("ShortcutText") is { } shortcut)
            item.ShortcutText = shortcut;
        if (ctx.BoolAttribute("IsEnabled") is { } enabled)
            item.IsEnabled = enabled;
        if (ctx.BoolAttribute("IsChecked") is { } isChecked)
            item.IsChecked = isChecked;
        if (ctx.EnumAttribute<SemanticVariant>("Variant") is { } variant)
            item.Variant = variant;
        item.Children.AddRange(children);
        return item;
    }

    private static CascadeNode BuildCascadeNode(DramlChildContext ctx)
    {
        var node = new CascadeNode(ctx.Require("Text"));
        if (ctx.BoolAttribute("HasLazyChildren") is { } lazy)
            node.HasLazyChildren = lazy;
        node.Children.AddRange(ctx.Items(BuildCascadeNode));
        return node;
    }
}
