namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Isolated content surface — desktop equivalent of the web template's
/// <c>&lt;Frame&gt;</c> (which renders an <c>&lt;iframe&gt;</c> for
/// sandboxed inner content). Win32UI doesn't have an embedded-browser or
/// child-document concept, so this control falls back to a bordered
/// <see cref="Panel"/>-style container — visually a "framed region" with
/// the same shape as an iframe placeholder. Apps that need real isolated
/// content (HTML, embedded web view) would integrate a WebView2 host.
/// </summary>
public class Frame : Panel
{
    public Frame()
    {
        Surface = SurfaceLevel.Sunken;
        ShowBorder = true;
        CornerRadius = Tokens.RadiusMd;
        Padding = new Padding(0);
    }
}
