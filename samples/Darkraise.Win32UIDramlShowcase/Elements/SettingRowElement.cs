namespace Darkraise.Win32UIDramlShowcase.Elements;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UIShowcase.Settings.Controls;

/// <summary>
/// Markup bridge for the <c>.Core</c> <see cref="SettingRow"/> composition helper (which is a
/// static builder, not a control, so it can't be a draml element directly). Exposes
/// <c>Title</c>/<c>Description</c>/<c>Stacked</c> as static string/bool draml attributes and hosts
/// one bindable child through the <c>&lt;Content&gt;</c> slot; the child's <c>{Bind}</c> resolves
/// against the screen ViewModel because the loader builds item content with the DataContext.
/// </summary>
/// <remarks>
/// The row is composed lazily on first measure: by then the loader has applied every attribute and
/// built the content child, so a single deferred build captures the final Title/Description/Content
/// without the re-parenting churn of rebuilding on each setter.
/// </remarks>
public sealed class SettingRowElement : Panel
{
    private string _title = "";
    private string _description = "";
    private bool _stacked;
    private Control? _content;
    private bool _built;

    public SettingRowElement() => Layout = new StackLayout(Orientation.Vertical, 0);

    public string RowTitle
    {
        set => _title = value;
    }

    public string RowDescription
    {
        set => _description = value;
    }

    public bool Stacked
    {
        set => _stacked = value;
    }

    public void SetContent(Control content) => _content = content;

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

        Control built =
            _content is null ? SettingRow.Info(_title, _description)
            : _stacked ? SettingRow.Stacked(_title, _description, _content)
            : SettingRow.Build(_title, _description, _content);
        Add(built);
    }
}
