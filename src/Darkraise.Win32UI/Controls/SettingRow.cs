namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// One row of a settings card: a 600-weight title over a muted, wrapping description on the left and the
/// control that sets it on the right, or, <see cref="Stacked"/>, that control full-width under the text.
/// Rows carry no border; the card composes dividers between them.
/// </summary>
public class SettingRow : Panel
{
    [ThemeExempt("title-to-description gap of the settings-row recipe, below the smallest spacing token")]
    private const int DescriptionGap = 2;

    [ThemeExempt("semibold title of the settings-row recipe; the weight tokens have no 600 step")]
    private const int TitleWeight = 600;

    private string _title = "";
    private string _description = "";
    private bool _stacked;
    private Control? _content;
    private Control? _info;
    private bool _dirty = true;

    public SettingRow() => Padding = RowPadding;

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public string Description
    {
        get => _description;
        set => Set(ref _description, value);
    }

    /// <summary>Put <see cref="Content"/> full-width under the text instead of beside it.</summary>
    public bool Stacked
    {
        get => _stacked;
        set => Set(ref _stacked, value);
    }

    /// <summary>The control that sets this row's value. Several controls go in one horizontal stack.</summary>
    public Control? Content
    {
        get => _content;
        set => Set(ref _content, value);
    }

    /// <summary>Replaces the title and description block, for a title that carries more than text.</summary>
    public Control? Info
    {
        get => _info;
        set => Set(ref _info, value);
    }

    [ThemeExempt("structural zero side insets; the only live metric is the SpacingMd top and bottom")]
    private static Padding RowPadding => new(0, Tokens.SpacingMd, 0, Tokens.SpacingMd);

    [ThemeExempt("structural zero insets around the exempt DescriptionGap")]
    private static Margin DescriptionMargin => new(0, DescriptionGap, 0, 0);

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

    // Built on measure, not per setter: an initializer sets several properties in a row, and the caller's
    // Content must be detached, never disposed, when the row is recomposed.
    private void EnsureBuilt()
    {
        if (!_dirty)
            return;
        _dirty = false;
        foreach (var child in Children.ToList())
            Detach(child);
        // The caller's controls may still sit inside the wrappers the last build made.
        Release(_content);
        Release(_info);

        var info = _info ?? BuildInfo();
        if (_content is null)
        {
            Layout = new StackLayout(Orientation.Vertical);
            Add(info);
        }
        else if (_stacked)
        {
            Add(View.VStack(info, _content).Gap(StackGap.Md).Build());
            Layout = new StackLayout(Orientation.Vertical);
        }
        else
        {
            var cluster = View.HStack(_content).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
            Add(View.DockPanel().Dock(cluster, DockPosition.Right).Fill(info).Build());
            Layout = new StackLayout(Orientation.Vertical);
        }
    }

    private static void Release(Control? control)
    {
        if (control?.Parent is ContainerControl owner)
            owner.Detach(control);
    }

    private StackPanel BuildInfo()
    {
        var title = View.Label(_title).FontSize(FontSize.Body).Wrap().Build();
        title.FontWeight = TitleWeight;
        var description = View.Label(_description).FontSize(FontSize.Small).Muted().Wrap().Build();
        description.Margin = DescriptionMargin;
        var stack = new StackPanel { Gap = StackGap.None };
        stack.Add(title);
        stack.Add(description);
        return stack;
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Padding = RowPadding;
    }

    /// <summary>Release a <see cref="Content"/> or <see cref="Info"/> this row never parented. They join
    /// <see cref="ContainerControl.Children"/> only in the first measure, so a row on a tab page nothing
    /// ever activated is never built — and DisposeTree recurses Children, so the caller's control would
    /// outlive the row along with every static-event handler it holds.</summary>
    protected override void OnDisposing()
    {
        DisposeDetached(_content);
        DisposeDetached(_info);
        base.OnDisposing();
    }

    // A built row's content was already disposed through Children (DisposeTree nulls Parent and sets
    // IsDisposed before this runs), and content something else re-parented belongs to that owner.
    private static void DisposeDetached(Control? control)
    {
        if (control is { Parent: null, IsDisposed: false })
            DisposeTree(control);
    }
}
