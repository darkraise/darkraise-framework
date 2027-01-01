namespace Darkraise.Win32UIDemo;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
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
    public sealed record Entry(string Name, IconKind Icon, System.Func<Control> Build, string Category = "Components");

    // Stamp a category onto a category class's entries so the sidebar can group them.
    private static System.Collections.Generic.IEnumerable<Entry> InCategory(
        string category,
        System.Collections.Generic.IEnumerable<Entry> entries
    ) => entries.Select(e => e with { Category = category });

    public static readonly List<Entry> All =
    [
        .. ThemeDemos.Entries(),
        .. TokenGalleryDemos.Entries(),
        .. ButtonsDemos.Entries(),
        .. TextInputDemos.Entries(),
        .. DateTimeDemos.Entries(),
        .. SelectionDemos.Entries(),
        .. RangeDemos.Entries(),
        .. StatusDemos.Entries(),
        .. FeedbackDemos.Entries(),
        .. OverlayDemos.Entries(),
        .. ModalDemos.Entries(),
        .. WindowDialogDemos.Entries(),
        .. ToolWindowDemos.Entries(),
        .. FileDialogDemos.Entries(),
        .. TrayIconDemos.Entries(),
        .. ContainerDemos.Entries(),
        .. NavigationDemos.Entries(),
        .. DataDemos.Entries(),
        .. ThumbnailGridDemos.Entries(),
        .. ImageInspectorDemos.Entries(),
        .. WebViewDemos.Entries(),
        .. WebViewerDemos.Entries(),
        .. BrowserDemos.Entries(),
        .. ModelViewDemos.Entries(),
        .. ModelInspectorDemos.Entries(),
        .. WaveformViewDemos.Entries(),
        .. DragDropDemos.Entries(),
        .. CommitGraphDemos.Entries(),
        .. DiffViewDemos.Entries(),
        .. MergeViewDemos.Entries(),
        .. ForkViewsDemos.Entries(),
        .. CodeDisplayDemos.Entries(),
        .. CodeEditorDemos.Entries(),
        .. InCategory("Graph", NodeGraphDemos.Entries()),
        .. MediaDemos.Entries(),
        .. MvvmDemos.Entries(),
        .. DramlDemos.Entries(),
        // Layout primitives + WPF-style panels share one "Layout" sidebar group.
        .. InCategory("Layout", LayoutPrimitiveDemos.Entries()),
        .. InCategory("Layout", PanelLayoutDemos.Entries()),
        .. InCategory("Layout", BorderDemos.Entries()),
        .. InCategory("Layout", ResponsiveDemos.Entries()),
        // Accessibility / keyboard walk of the §10 operability contract.
        .. InCategory("Keyboard", KeyboardDemos.Entries()),
        .. FontDemos.Entries(),
        .. ZoomDemos.Entries(),
        .. InCategory("Imaging", ImageEditorDemos.Entries()),
    ];

    // ─── Shared page helpers (used by every Demos/*.cs category class) ───────

    internal static Control Page(string title, string description, params Control[] body)
    {
        // Stack + Box + Inline use the framework default spacing tokens
        // (Tokens.StackGap / ContainerPadding) for consistent page padding and gap.
        var content = new LPC.StackPanel { Gap = LPC.StackGap.Density };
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
        var bodyStack = new LPC.StackPanel { Gap = LPC.StackGap.Density };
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

    // A start-aligned horizontal row used by pages that lay out many variant swatches at once.
    // Overflows past its width rather than wrapping — Inline has no wrap support; a page that
    // needs real wrapping should use WrapPanel instead.
    internal static Control WrapRow(params Control[] items)
    {
        var r = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        foreach (var c in items)
            r.Add(c);
        return r;
    }

    // A titled sub-section for a demo page: a small muted heading above its body
    // items, used to group variants / sizes / states within one component page.
    internal static Control Section(string heading, params Control[] items)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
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

    /// <summary>
    /// A titled sub-section whose heading carries a "view code" button; clicking it pops a read-only,
    /// syntax-highlighted <see cref="CodeDisplay"/> with the snippet that produces the showcase.
    /// </summary>
    internal static Control Section(string heading, string code, params Control[] items)
    {
        var header = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        header.Add(
            new Label
            {
                Text = heading,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
            }
        );
        header.Add(CodeButton(code));

        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(header);
        foreach (var c in items)
            stack.Add(c);
        return stack;
    }

    /// <summary>
    /// Standard "Border options" showcase shared by every has-border control's page: the SAME control
    /// rendered three ways via the universal Control border knobs (accent <c>BorderColor</c>, a per-edge
    /// <c>BorderThickness</c>, and a pill <c>CornerRadius</c>). <paramref name="make"/> must return a fresh,
    /// content-populated instance on each call (it is invoked once per variant).
    /// </summary>
    internal static Control BorderOptionsShowcase(Func<Control> make, int? pillRadius = 999)
    {
        var accent = ThemeManager.Current.Primary.Base;
        Control Variant(Action<Control> configure)
        {
            var c = make();
            configure(c);
            return c;
        }
        var variants = new List<Control>
        {
            Variant(c => c.BorderColor = accent),
            Variant(c => c.BorderThickness = new Darkraise.Win32UI.Graphics.BorderThickness(0, 0, 0, 3)),
        };
        if (pillRadius.HasValue)
            variants.Add(Variant(c => c.CornerRadius = pillRadius.Value));
        var snippetLines =
            "// BorderColor / BorderThickness / CornerRadius are on the Control base — they work on any control:\n"
            + "ctrl.BorderColor = accent;\n"
            + "ctrl.BorderThickness = new BorderThickness(0, 0, 0, 3); // per-edge";
        if (pillRadius.HasValue)
            snippetLines += $"\nctrl.CornerRadius = {pillRadius}; // pill (0 = square, null = theme default)";
        return Section("Border options (universal knobs)", snippetLines, WrapRow(variants.ToArray()));
    }

    // A compact "</>" button that opens a popover showing the supplied code snippet in a CodeDisplay.
    // The popover-hosted CodeDisplay is fully interactive: Ctrl+C copies, Ctrl+A selects all, Ctrl+F
    // opens the find bar, and right-click context menus are interactive and dismiss correctly. Sections
    // that include code snippets will have one of these buttons via the 3-arg Section(heading, code, items)
    // overload.
    internal static Control CodeButton(string code)
    {
        code = code.Trim('\n');
        var button = new Button
        {
            Icon = IconKind.Code2,
            Variant = ButtonVariant.Ghost,
            IconSize = 15f,
            Width = 30,
            Height = 26,
        };

        const int MaxW = 760;
        const int MaxH = 440;
        var lines = code.Split('\n');
        int maxLen = 1;
        foreach (var l in lines)
            maxLen = System.Math.Max(maxLen, l.Length);
        // Size to fit the longest line so there is no horizontal scrollbar (snippets are formatted to
        // stay within MaxW), and cap the height so the popover never grows past the view (taller
        // snippets scroll vertically inside the CodeDisplay).
        int width = System.Math.Clamp((int)(maxLen * 8.0f) + 56, 320, MaxW);
        int height = System.Math.Min(lines.Length * 19 + 14, MaxH);

        var view = new CodeDisplay
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = width,
            Height = height,
            ShowLineNumbers = false,
            ShowCopyButton = true,
            // CodeDisplay's chrome is sealed (T-5.22): it always paints its own Tokens.RadiusMd corners
            // and ignores CornerRadius, so it can no longer be forced flat/square to match the popover's
            // frame exactly. ShowBorder = false at least keeps it borderless.
            ShowBorder = false,
        };

        _ = new Popover
        {
            Target = button,
            Content = view,
            Placement = PopoverPlacement.BottomEnd,
            ContentPadding = 0,
            MaxWidth = MaxW,
            MaxHeight = MaxH,
        };
        View.Tooltip(button, "View code");
        return button;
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
