namespace Darkraise.Win32UIDemo;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.Demos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Per-component demo registry. <see cref="All"/> aggregates the per-category
/// demo classes under <c>Demos/</c>, one entry per component. Each entry maps a
/// component name to its sidebar icon + content factory. The shell re-sorts
/// entries alphabetically with the Theme page pinned first, so the aggregation
/// order here is not significant.
/// </summary>
internal static class ComponentDemos
{
    public sealed record Entry(string Name, IconKind Icon, System.Func<Control> Build);

    public static readonly List<Entry> All =
    [
        .. ThemeDemos.Entries(),
        .. ButtonsDemos.Entries(),
        .. TextInputDemos.Entries(),
        .. DateTimeDemos.Entries(),
        .. SelectionDemos.Entries(),
        .. RangeDemos.Entries(),
        .. StatusDemos.Entries(),
        .. FeedbackDemos.Entries(),
        .. OverlayDemos.Entries(),
        .. ModalDemos.Entries(),
        .. ContainerDemos.Entries(),
        .. NavigationDemos.Entries(),
        .. DataDemos.Entries(),
        .. CodeDisplayDemos.Entries(),
        .. MediaDemos.Entries(),
        .. LayoutPrimitiveDemos.Entries(),
        .. PanelLayoutDemos.Entries(),
    ];

    // ─── Shared page helpers (used by every Demos/*.cs category class) ───────

    internal static Control Page(string title, string description, params Control[] body)
    {
        // Stack + Box + Inline use the framework default spacing tokens
        // (Tokens.StackGap / ContainerPadding) for consistent page padding and gap.
        var content = new LPC.Stack { Gap = LPC.StackGap.Density };
        content.Add(
            new Label
            {
                Text = title,
                FontSizeKind = FontSize.Xl,
                FontWeight = 700,
            }
        );
        content.Add(
            new Label
            {
                Text = description,
                TextColor = ThemeColor.Muted,
                Wrap = true,
            }
        );
        content.Add(new Divider());
        var bodyStack = new LPC.Stack { Gap = LPC.StackGap.Density };
        foreach (var c in body)
            bodyStack.Add(c);
        content.Add(bodyStack);

        var page = new LPC.Box { Spacing = LPC.Box.BoxPadding.Density };
        page.Add(content);

        var sv = new ScrollViewer();
        sv.Add(page);
        return sv;
    }

    internal static Control Row(params Control[] items)
    {
        var r = new LPC.Inline { Gap = LPC.StackGap.Density };
        foreach (var c in items)
            r.Add(c);
        return r;
    }

    // A start-aligned horizontal row that wraps to the next line when it runs
    // out of width — used by pages that lay out many variant swatches at once.
    internal static Control WrapRow(params Control[] items)
    {
        var r = new LPC.Inline
        {
            Gap = LPC.StackGap.Sm,
            Align = StackAlign.Center,
            Wrap = true,
        };
        foreach (var c in items)
            r.Add(c);
        return r;
    }

    // A titled sub-section for a demo page: a small muted heading above its body
    // items, used to group variants / sizes / states within one component page.
    internal static Control Section(string heading, params Control[] items)
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Sm };
        stack.Add(
            new Label
            {
                Text = heading,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
            }
        );
        foreach (var c in items)
            stack.Add(c);
        return stack;
    }

    // A labelled, bordered region panel for the page-layout showcase demos.
    // The border plus a distinct numeric surface tier per slot keeps the
    // structure legible; role surfaces like Base/Sidebar/Header collapse to
    // the page background in dark mode and would otherwise render invisible.
    internal static Panel RegionPanel(string label, SurfaceLevel surface, int width = 0)
    {
        var panel = new Panel
        {
            Surface = surface,
            ShowBorder = true,
            Padding = new Padding(12),
        };
        if (width > 0)
            panel.Width = width;
        panel.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        return panel;
    }
}
