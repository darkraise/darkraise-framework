namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Tab <see cref="TabItem.HeaderTemplate"/> factory (shared doc §2.8): icon + label +
/// trailing affordance — a 6px <c>ForegroundMuted</c> dot when the document is dirty,
/// an optional close button when clean. Photo uses the dot-only configuration
/// (<c>onClose</c> null); the code editor supplies both.
/// </summary>
public static class DirtyTabHeader
{
    public static Func<TabItem, Control> Create(IconKind icon, Func<TabItem, bool> isDirty, Action<TabItem>? onClose = null)
    {
        return tab =>
        {
            var children = new List<Control>
            {
                View.Icon(icon).Size(14).Color(ThemeColor.Muted).Build(),
                View.Label(tab.Header).FontSize(FontSize.Sm).Build(),
            };
            if (isDirty(tab))
                children.Add(new DirtyDot());
            else if (onClose is not null)
                children.Add(
                    View.Button("×").Variant(ButtonVariant.Ghost).OnClick(() => onClose(tab)).Width(18).Height(18).Build()
                );
            return View.HStack([.. children]).Gap(StackGap.Xs).Align(StackAlign.Center).Build();
        };
    }

    private sealed class DirtyDot : Control
    {
        public DirtyDot() => IsHitTestVisible = false;

        protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

        public override Size MeasureOverride(Size available) => new(6, 6);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            ctx.FillEllipse(0, 0, Width, Height, Tokens.ForegroundMuted);
        }
    }
}
