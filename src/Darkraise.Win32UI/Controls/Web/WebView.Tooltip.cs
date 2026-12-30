namespace Darkraise.Win32UI.Controls.Web;

public sealed partial class WebView
{
    // Chrome cuts a tooltip off there.
    private const int MostTooltipLetters = 1024;

    private Tooltip? _tooltip;
    private string? _hoveredTitle;

    internal Tooltip? TooltipForTest => _tooltip;

    // Opens tooltips without a window.
    internal bool HwndFreeTooltipForTest { get; init; }

    // Shows the title of what is under the pointer, once that rests. One of another element takes the place of an open one at
    // the pointer, which closing it and starting over does.
    private void SyncTooltip(string? title)
    {
        if (title == _hoveredTitle)
            return;
        _hoveredTitle = title;
        if (_tooltip is not null)
            _tooltip.Target = null;
        if (title is null)
            return;
        _tooltip ??= new Tooltip { MaxWidth = 400, HwndFreeOpenForTest = HwndFreeTooltipForTest };
        int length = Math.Min(title.Length, MostTooltipLetters);
        if (length < title.Length && char.IsHighSurrogate(title[length - 1]))
            length--;
        _tooltip.Text = title[..length];
        _tooltip.Target = this;
        _tooltip.BeginHover();
    }
}
