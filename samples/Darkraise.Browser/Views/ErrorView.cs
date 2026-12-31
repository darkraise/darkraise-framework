using Darkraise.Browser.Model;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>What stands in place of a page that could not be shown. It is made of the browser's own controls.</summary>
internal sealed class ErrorView : Panel
{
    private readonly Action<ErrorAction> _act;
    private readonly Icon _icon = new() { IconSize = 40, Color = ThemeColor.Muted };
    private readonly Label _title = View.Label("").FontSize(FontSize.Heading).Wrap().Center().Build();
    private readonly Label _sentence = View.Label("").Wrap().Center().Build();
    private readonly Label _address = View.Label("").Muted().Wrap().Center().Build();
    private readonly LPC.Inline _buttons = new() { Gap = LPC.StackGap.Sm };
    private ErrorPage? _shown;

    public ErrorView(Action<ErrorAction> act)
    {
        _act = act;
        Surface = SurfaceLevel.Base;
        var content = new LPC.StackPanel
        {
            Gap = LPC.StackGap.Md,
            MaxWidth = 520,
            Align = StackAlign.Center,
            Padding = new(24),
        };
        foreach (Control part in new Control[] { _icon, _title, _sentence, _address, _buttons })
            content.Add(part);
        var center = new LPC.Center();
        center.Add(content);
        Add(center);
    }

    internal IReadOnlyList<Control> Buttons => _buttons.Children;

    internal string Title => _title.Text;

    /// <summary>The error shown; the same one as long as nothing of it changes.</summary>
    internal ErrorPage? Shown => _shown;

    public void Show(ErrorPage page, TabState state)
    {
        if (_shown is { } shown && page with { Actions = shown.Actions } == shown && page.Actions.SequenceEqual(shown.Actions))
            return;
        _shown = page;
        _icon.Kind = state switch
        {
            TabState.Offline => IconKind.WifiOff,
            TabState.CertificateError => IconKind.ShieldAlert,
            _ => IconKind.FileX,
        };
        _icon.Color = state == TabState.CertificateError ? ThemeColor.Destructive : ThemeColor.Muted;
        _title.Text = page.Title;
        _sentence.Text = page.Sentence;
        _address.Text = page.Address;
        _buttons.ReplaceChildren([.. page.Actions.Select(Button)]);
        AutomationName = $"{page.Title}. {page.Sentence}";
        RequestHostLayout();
    }

    private Button Button(ErrorAction action, int index)
    {
        var button = new Button
        {
            Text = action switch
            {
                ErrorAction.TryAgain => "Try again",
                ErrorAction.GoBack => "Go back",
                _ => "Open anyway",
            },
            Variant = index == 0 ? ButtonVariant.Primary : ButtonVariant.Outline,
        };
        button.Click += () => _act(action);
        return button;
    }
}
