namespace Darkraise.Win32UIDemo.Demos;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ZoomDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Zoom",
            IconKind.ZoomIn,
            () =>
                Page(
                    "Zoom",
                    "App-wide UI zoom on VS Code's ladder: −8..+8, 1.2× per step. Turned on with "
                        + "ApplicationConfiguration.EnableZoom and saved across restarts with PersistZoom.",
                    BuildZoom()
                )
        );
    }

    private static Control BuildZoom()
    {
        var card = new Card { Width = 520 };

        var buttons = new LPC.Inline { Gap = LPC.StackGap.Sm };
        var zoomOut = new Button { Text = "Zoom out" };
        zoomOut.Click += AppZoom.ZoomOut;
        var reset = new Button { Text = "Reset" };
        reset.Click += AppZoom.Reset;
        var zoomIn = new Button { Text = "Zoom in" };
        zoomIn.Click += AppZoom.ZoomIn;
        buttons.Add(zoomOut);
        buttons.Add(reset);
        buttons.Add(zoomIn);
        buttons.Add(new ZoomPercentLabel());

        card.Add(buttons);
        card.Add(
            new Label
            {
                Text = "Ctrl+= or Ctrl++ zooms in, Ctrl+- zooms out, Ctrl+0 resets; the numpad keys work too.",
                Wrap = true,
            }
        );
        return card;
    }

    // Follows a static event, so it must unsubscribe when the page is torn down or the event would pin it.
    private sealed class ZoomPercentLabel : Label
    {
        public ZoomPercentLabel()
        {
            Text = AppZoom.Percent;
            FontSizeKind = FontSize.Lg;
            FontWeight = 700;
            AppZoom.Changed += OnZoomChanged;
        }

        private void OnZoomChanged() => Text = AppZoom.Percent;

        protected override void OnDisposing()
        {
            AppZoom.Changed -= OnZoomChanged;
            base.OnDisposing();
        }
    }
}
