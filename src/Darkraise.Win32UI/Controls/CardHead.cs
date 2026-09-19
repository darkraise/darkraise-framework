namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The header row a settings card starts its content with: a muted icon and an Emphasis 600-weight title,
/// with an optional control docked at the trailing edge (a "Restore defaults" button).
/// </summary>
public class CardHead : Panel
{
    [ThemeExempt("icon size of the card-head recipe")]
    private const int IconSize = 15;

    [ThemeExempt("semibold title of the card-head recipe; the weight tokens have no 600 step")]
    private const int TitleWeight = 600;

    private IconKind? _icon;
    private string _title = "";
    private Control? _trailing;
    private bool _dirty = true;

    public CardHead() => Layout = new StackLayout(Orientation.Vertical);

    public IconKind? Icon
    {
        get => _icon;
        set => Set(ref _icon, value);
    }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public Control? Trailing
    {
        get => _trailing;
        set => Set(ref _trailing, value);
    }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        _dirty = true;
        RequestHostLayout();
        Invalidate();
    }

    public override Size MeasureOverride(Size available)
    {
        EnsureBuilt();
        return base.MeasureOverride(available);
    }

    private void EnsureBuilt()
    {
        if (!_dirty)
            return;
        _dirty = false;
        foreach (var child in Children.ToList())
            Detach(child);
        if (_trailing?.Parent is ContainerControl owner)
            owner.Detach(_trailing);

        var title = View.Label(_title).FontSize(FontSize.Emphasis).Build();
        title.FontWeight = TitleWeight;
        Control head = _icon is { } icon
            ? View.HStack(View.Icon(icon).Size(IconSize).Color(ThemeColor.Muted).Build(), title)
                .Gap(StackGap.Sm)
                .Align(StackAlign.Center)
                .Build()
            : title;
        Add(_trailing is null ? head : View.DockPanel().Dock(_trailing, DockPosition.Right).Fill(head).Build());
    }
}
