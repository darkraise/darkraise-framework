namespace Darkraise.Win32UIDramlShowcase.Elements;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// Markup bridge for the <c>.Core</c> <see cref="CardHead"/> composition helper: a muted icon plus
/// a 600-weight title, with an optional trailing control supplied through the <c>&lt;Content&gt;</c>
/// slot (e.g. a "Restore defaults" button). Composed lazily on first measure, once the loader has
/// applied the Icon/Title attributes and built the trailing content.
/// </summary>
public sealed class CardHeadElement : Panel
{
    private IconKind _icon = IconKind.Circle;
    private string _title = "";
    private Control? _trailing;
    private bool _built;

    public CardHeadElement() => Layout = new StackLayout(Orientation.Vertical, 0);

    public IconKind HeadIcon
    {
        set => _icon = value;
    }

    public string HeadTitle
    {
        set => _title = value;
    }

    public void SetTrailing(Control trailing) => _trailing = trailing;

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    public override Size MeasureOverride(Size available)
    {
        EnsureBuilt();
        return base.MeasureOverride(available);
    }

    private void EnsureBuilt()
    {
        if (_built)
            return;
        _built = true;
        Add(CardHead.Build(_icon, _title, _trailing));
    }
}
