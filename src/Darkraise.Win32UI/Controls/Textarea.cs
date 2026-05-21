namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Multi-line text input — mirrors the web template's <c>&lt;Textarea&gt;</c>.
/// Hosts a native ES_MULTILINE EDIT control under the hood (same offscreen
/// host trick TextBox uses); D2D paints the visible text on top so theming
/// stays in our control.
/// </summary>
/// <remarks>
/// This first cut reuses <see cref="TextBox"/>'s native EDIT plumbing with
/// MULTILINE + WANTRETURN styles. Visible text rendering uses the
/// single-line layout for now — multi-line scroll, wrap behaviour, and
/// per-line hit-test for selection drag are deferred to a follow-up that
/// adds line-by-line painting via DirectWrite text layouts.
/// </remarks>
public class Textarea : TextBox
{
    public Textarea()
    {
        // Default to ~4-line height; consumers can override via Height.
        Height = 96;
    }
}
