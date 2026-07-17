namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Card header row (shared doc §2.10): muted 15px icon + 600-weight title, with an
/// optional right-docked trailing control (e.g. a "Restore defaults" button).
/// </summary>
public static class CardHead
{
    public static Control Build(IconKind icon, string title, Control? trailing = null)
    {
        var titleLabel = View.Label(title).FontSize(FontSize.Emphasis).Build();
        titleLabel.FontWeight = 600;
        var head = View.HStack(View.Icon(icon).Size(15).Color(ThemeColor.Muted).Build(), titleLabel)
            .Gap(StackGap.Sm)
            .Align(StackAlign.Center)
            .Build();
        if (trailing is null)
            return head;
        return View.DockPanel().Dock(trailing, DockPosition.Right).Fill(head).Build();
    }
}
