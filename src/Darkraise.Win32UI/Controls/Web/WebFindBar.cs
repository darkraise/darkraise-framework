using System.Globalization;
using Darkraise.Web;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

/// <summary>The bar over a <see cref="WebView"/> that looks for a text in its page.</summary>
internal sealed class WebFindBar : Panel
{
    private const int InputWidth = 200;
    private const int CounterWidth = 88;

    private readonly Label _counter = new()
    {
        TextColor = ThemeColor.Muted,
        FontSizeKind = FontSize.Small,
        Width = CounterWidth,
    };
    private readonly Control[] _row;

    internal WebFindBar(Func<bool> isShiftDown)
    {
        UsesBoxModel = true;
        _row = [Input, _counter, CaseToggle, Previous, Next, Close];
        foreach (Control control in _row)
            Add(control);
        View.Tooltip(CaseToggle, "Match case");
        View.Tooltip(Previous, "Previous match (Shift+F3)");
        View.Tooltip(Next, "Next match (F3)");
        View.Tooltip(Close, "Close (Esc)");

        Input.TextChanged += _ => QueryChanged?.Invoke();
        CaseToggle.Click += () => QueryChanged?.Invoke();
        Input.Submitted += () => Stepped?.Invoke(isShiftDown());
        Input.Cancelled += () => CloseRequested?.Invoke();
        Previous.Click += () => Stepped?.Invoke(true);
        Next.Click += () => Stepped?.Invoke(false);
        Close.Click += () => CloseRequested?.Invoke();
        SizeRow();
    }

    internal event Action? QueryChanged;

    // Whether to the match before.
    internal event Action<bool>? Stepped;

    internal event Action? CloseRequested;

    internal TextBox Input { get; } =
        new()
        {
            Flat = true,
            Placeholder = "Find in page",
            Width = InputWidth,
        };

    internal FindReplaceBar.ToggleIconButton CaseToggle { get; } = new() { Icon = IconKind.CaseSensitive };

    internal Button Previous { get; } = IconButton(IconKind.ChevronUp);

    internal Button Next { get; } = IconButton(IconKind.ChevronDown);

    internal Button Close { get; } = IconButton(IconKind.X);

    internal string Counter => _counter.Text;

    internal void Show(WebFindResult found)
    {
        string more = found.IsComplete ? "" : "+";
        string text =
            Input.Text.Length == 0 ? ""
            : found.Count == 0 ? "No results"
            : string.Create(CultureInfo.InvariantCulture, $"{found.Current} of {found.Count}{more}");
        if (_counter.Text != text)
            _counter.Text = text;
    }

    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Overlay;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceOverlay,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            Shadows = Tokens.Raise2,
            ClipChildren = false,
        };

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        SizeRow();
    }

    public override Size MeasureOverride(Size available) => new(LayOutRow(apply: false), Tokens.SpacingSm * 2 + Tokens.CellSm);

    public override void PerformLayout()
    {
        if (IsVisualNode ? Width > 0 && Height > 0 : Handle != IntPtr.Zero)
            LayOutRow(apply: true);
    }

    private static Button IconButton(IconKind icon) =>
        new()
        {
            Variant = ButtonVariant.Ghost,
            Icon = icon,
            IconSize = 16f,
        };

    private void SizeRow()
    {
        int side = Tokens.CellSm;
        Input.Height = _counter.Height = side;
        foreach (Control button in (Control[])[CaseToggle, Previous, Next, Close])
            button.Width = button.Height = side;
    }

    // The row's width with the padding.
    private int LayOutRow(bool apply)
    {
        int x = Tokens.SpacingSm;
        foreach (Control control in _row)
        {
            int width = control.Width;
            if (apply)
                control.ArrangeOverride(new Rectangle(x, Tokens.SpacingSm, width, Tokens.CellSm));
            x += width + Tokens.SpacingXs;
        }
        return x - Tokens.SpacingXs + Tokens.SpacingSm;
    }
}
