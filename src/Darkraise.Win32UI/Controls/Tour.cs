namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Guided product-tour overlay — mirrors the web template's
/// <c>&lt;Tour&gt;</c>. Renders a dimmed backdrop with a spotlight cut-out
/// over the current step's anchor control and a tooltip bubble with
/// next/prev navigation.
/// </summary>
/// <remarks>
/// The spotlight cut-out (a hole in the backdrop revealing the anchor
/// control) needs path-based clipping with even-odd fill rule, which the
/// renderer doesn't expose yet. This first cut renders the bubble + dim
/// backdrop without the cut-out — usable for "Welcome" overlays where
/// the spotlight effect isn't strictly required. The cut-out lands
/// alongside path-based clip support.
/// </remarks>
public class Tour : Dialog
{
    public Tour()
    {
        Dismissible = false;
        Title = "Welcome";
    }

    private readonly System.Collections.Generic.List<TourStep> _steps = [];
    private int _currentIndex;

    public Tour AddStep(string title, string body)
    {
        _steps.Add(new TourStep(title, body));
        if (_steps.Count == 1)
            ApplyStep();
        return this;
    }

    public void Next()
    {
        _currentIndex++;
        if (_currentIndex >= _steps.Count)
        {
            IsOpen = false;
            return;
        }
        ApplyStep();
    }

    public void Prev()
    {
        if (_currentIndex == 0)
            return;
        _currentIndex--;
        ApplyStep();
    }

    private void ApplyStep()
    {
        if (_currentIndex < _steps.Count)
        {
            Title = _steps[_currentIndex].Title;
            Content = new Label { Text = _steps[_currentIndex].Body, Wrap = true };
        }
        Invalidate();
    }

    private record TourStep(string Title, string Body);
}
