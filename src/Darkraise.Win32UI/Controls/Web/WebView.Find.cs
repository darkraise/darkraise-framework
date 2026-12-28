using Darkraise.Web;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Controls.Web;

// Find in page: Ctrl+F and F3 open a bar over the page's top right corner, Escape closes it.
public sealed partial class WebView
{
    private WebFindBar? _findBar;

    /// <summary>
    /// Gets or sets whether Ctrl+F and F3 open the view's own find bar when the page leaves them. Defaults to true; a host with
    /// a find of its own turns it off.
    /// </summary>
    public bool UsesFindBar { get; set; } = true;

    /// <summary>Gets whether the find bar is open.</summary>
    public bool IsFindBarOpen => _findBar is { Visible: true };

    internal WebFindBar? FindBar => _findBar;

    /// <summary>Opens the find bar, or goes back to it, with the text looked for last, and highlights what matches.</summary>
    public void ShowFindBar() => ShowFindBar(text: null);

    /// <summary>Opens the find bar with a text to look for, and highlights what matches.</summary>
    /// <param name="text">The text, or null for the one looked for last.</param>
    public void ShowFindBar(string? text)
    {
        if (_findBar is null)
        {
            _findBar = new WebFindBar(() => (Modifiers() & WebModifiers.Shift) != 0);
            _findBar.Input.KeyInterceptor = key => KeyOf(key, isDown: true) is { Key: "F3" } step && FindsBy(step);
            _findBar.QueryChanged += Search;
            _findBar.Stepped += Step;
            _findBar.CloseRequested += CloseFindBar;
            Add(_findBar);
        }
        else if (!_findBar.Visible)
            _findBar.Visible = true;
        if (text is not null)
            _findBar.Input.Text = text;
        ArrangeFindBar();
        _findBar.Input.Focus();
        _findBar.Input.SelectAll();
        Search();
    }

    /// <summary>Closes the find bar and takes its highlights away.</summary>
    public void CloseFindBar()
    {
        if (_findBar is not { Visible: true } bar)
            return;
        bar.Visible = false;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this);
        _page?.StopFinding();
        Pump();
        Invalidate();
    }

    private void Search()
    {
        if (_page is null || _findBar is not { Visible: true } bar)
            return;
        _page.Find(bar.Input.Text, bar.CaseToggle.Checked);
        Pump();
    }

    private void Step(bool backwards)
    {
        _page?.FindNext(backwards);
        Pump();
    }

    private void SyncFindBar()
    {
        if (_page is not null && _findBar is { Visible: true } bar)
            bar.Show(_page.Found);
    }

    // Whether the key is one of the find bar's, which the page left.
    private bool FindsBy(WebKeyEvent key)
    {
        WebModifiers held = key.Modifiers & ~WebModifiers.Shift;
        if (key.Key == "Escape" && key.Modifiers == WebModifiers.None && IsFindBarOpen)
            CloseFindBar();
        else if (!UsesFindBar)
            return false;
        else if (key.Modifiers == WebModifiers.Control && (key.KeyCode == 'F' || key is { KeyCode: null, Key: "f" }))
            ShowFindBar();
        else if (key.Key == "F3" && held == WebModifiers.None)
        {
            if (IsFindBarOpen)
                Step((key.Modifiers & WebModifiers.Shift) != 0);
            else
                ShowFindBar();
        }
        else
            return false;
        return true;
    }

    private void ArrangeFindBar()
    {
        if (_findBar is not { Visible: true } bar)
            return;
        Rectangle content = LocalContentBox();
        Size size = bar.Measure(new Size(content.Width, content.Height));
        int left = Math.Max(content.X, content.X + content.Width - size.Width - Tokens.SpacingLg);
        bar.ArrangeOverride(new Rectangle(left, content.Y + Tokens.SpacingSm, size.Width, size.Height));
        Invalidate();
    }
}
