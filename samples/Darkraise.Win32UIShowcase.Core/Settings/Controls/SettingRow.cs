namespace Darkraise.Win32UIShowcase.Settings.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The settings card's row primitive (spec §2): left info block (13/600 label + 12 muted
/// description), right control cluster; a <see cref="Stacked"/> overload puts the info block
/// above a full-width control block (theme picker, checkbox group). Rows are separated by the
/// card composing a <see cref="Divider"/> between them, not by per-row borders.
/// </summary>
public static class SettingRow
{
    public static Control Build(string label, string description, params Control[] controls) =>
        Build(Info(label, description), controls);

    public static Control Build(Control info, params Control[] controls)
    {
        var cluster = View.HStack(controls).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        var row = View.DockPanel().Dock(cluster, DockPosition.Right).Fill(info).Build();
        return Pad(row);
    }

    public static Control Stacked(string label, string description, Control content)
    {
        var stack = View.VStack(Info(label, description), content).Gap(StackGap.Md).Build();
        return Pad(stack);
    }

    /// <summary>The left info block: label (Body/600) over description (Small, muted, wraps).</summary>
    public static Control Info(string label, string description)
    {
        var title = View.Label(label).FontSize(FontSize.Body).Build();
        title.FontWeight = 600;
        var desc = View.Label(description).FontSize(FontSize.Small).Muted().Wrap().Build();
        var stack = new Stack { Gap = StackGap.None };
        stack.Add(title);
        stack.Add(desc);
        desc.Margin = new Margin(0, 2, 0, 0);
        return stack;
    }

    private static Control Pad(Control content)
    {
        content.Margin = new Margin(0, 12, 0, 12);
        return content;
    }
}
