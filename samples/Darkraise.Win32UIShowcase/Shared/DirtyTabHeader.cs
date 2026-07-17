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
/// an optional close button when clean (<c>onClose</c> null gives the dot-only
/// configuration). <c>TabControl</c> invokes a HeaderTemplate exactly once per tab and
/// never re-runs it, so the built header is a live control: capture it at factory time
/// and pass it to <see cref="Refresh"/> after a dirty-state or rename change.
/// </summary>
public static class DirtyTabHeader
{
    public static Func<TabItem, Control> Create(IconKind icon, Func<TabItem, bool> isDirty, Action<TabItem>? onClose = null)
    {
        return tab => new HeaderView(tab, icon, isDirty, onClose);
    }

    /// <summary>Re-evaluate a live header built by a <see cref="Create"/> factory; no-op for other controls.</summary>
    public static void Refresh(Control header)
    {
        if (header is HeaderView view)
            view.Refresh();
    }

    private sealed class HeaderView : Panel
    {
        private readonly TabItem _tab;
        private readonly Func<TabItem, bool> _isDirty;
        private readonly Action<TabItem>? _onClose;
        private readonly Label _label;
        private Control? _trailing;
        private bool _dirty;

        public HeaderView(TabItem tab, IconKind icon, Func<TabItem, bool> isDirty, Action<TabItem>? onClose)
        {
            _tab = tab;
            _isDirty = isDirty;
            _onClose = onClose;
            // The header is hosted as a CHILD of the tab strip, and hit-testing returns the
            // deepest hit-visible control — an opaque header would swallow every tab click
            // (activation, middle-close, reorder-drag). Opting out lets clicks pass through
            // to the TabControl while the engine still descends to the close button.
            IsHitTestVisible = false;
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingXs) { Align = StackAlign.Center };

            var glyph = View.Icon(icon).Size(14).Color(ThemeColor.Muted).Build();
            glyph.IsHitTestVisible = false;
            _label = View.Label(tab.Header).FontSize(FontSize.Sm).Build();
            _label.IsHitTestVisible = false;
            Add(glyph);
            Add(_label);

            _dirty = isDirty(tab);
            ApplyTrailing();
        }

        internal void Refresh()
        {
            bool dirty = _isDirty(_tab);
            if (dirty == _dirty && _label.Text == _tab.Header)
                return;
            _label.Text = _tab.Header;
            _dirty = dirty;
            ApplyTrailing();
        }

        private void ApplyTrailing()
        {
            if (_trailing is not null)
                Remove(_trailing); // Remove disposes the child
            _trailing =
                _dirty ? new DirtyDot()
                : _onClose is { } close ? CloseButton(close)
                : null;
            if (_trailing is not null)
                Add(_trailing);
            RequestHostLayout();
            Invalidate();
        }

        private Button CloseButton(Action<TabItem> close) =>
            View.Button("×").Variant(ButtonVariant.Ghost).OnClick(() => close(_tab)).Width(18).Height(18).Build();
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
