namespace Darkraise.Win32UIDemo.Demos;

using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class FileDialogDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "File dialogs",
            IconKind.FolderOpen,
            () =>
                Page(
                    "File dialogs",
                    "System Open file / Save file / Open folder dialogs, built from Win32UI controls. Toggle between a "
                        + "separate WindowDialog and an in-window ModalDialog overlay. Theme-aware; two-pane native layout.",
                    BuildPage()
                )
        );
    }

    /// <summary>A scratch directory the New-folder walkthrough can create into without touching real files.</summary>
    private static string NewFolderPlayground()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Darkraise.Win32UIDemo", "new-folder-playground");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static Window? HostOf(Control c)
    {
        for (Control? cursor = c; cursor is not null; cursor = cursor.Parent)
            if (cursor is Window w)
                return w;
        return null;
    }

    private static Control BuildPage()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
        var result = new Label { Text = "Result: —" };
        var overlayToggle = new ToggleSwitch { IsOn = false };

        DialogPresentation Presentation() => overlayToggle.IsOn ? DialogPresentation.Overlay : DialogPresentation.Window;

        Button Trigger(string text, System.Func<Window, Task<string?>> show)
        {
            var btn = new Button { Text = text, Variant = ButtonVariant.Primary };
            btn.Click += () =>
            {
                var host = HostOf(btn);
                if (host is null)
                    return;
                _ = RunAsync(host);

                async Task RunAsync(Window h)
                {
                    var path = await show(h);
                    // The async result may resume off the UI thread — marshal the label update back.
                    MessageLoop.BeginInvoke(() => result.Text = "Result: " + (path ?? "(cancelled)"));
                }
            };
            return btn;
        }

        stack.Add(Section("Presentation", Row(new Label { Text = "In-window overlay" }, overlayToggle)));

        stack.Add(
            Section(
                "Dialogs",
                Row(
                    Trigger(
                        "Open file",
                        h => FileDialogs.OpenFileAsync(h, "Text (*.txt)|*.txt|All files|*.*", presentation: Presentation())
                    ),
                    Trigger(
                        "Save file",
                        h => FileDialogs.SaveFileAsync(h, defaultName: "untitled.txt", presentation: Presentation())
                    ),
                    Trigger("Open folder", h => FileDialogs.OpenFolderAsync(h, presentation: Presentation()))
                ),
                new Label
                {
                    Text =
                        "Navigate to an empty folder to see the empty-state overlay. The \"..\" (parent) row remains clickable "
                        + "to navigate up the tree.",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                },
                result
            )
        );

        stack.Add(
            Section(
                "New folder walkthrough",
                Row(
                    Trigger(
                        "Open folder (playground)",
                        h => FileDialogs.OpenFolderAsync(h, initialDir: NewFolderPlayground(), presentation: Presentation())
                    )
                ),
                new Label
                {
                    Text =
                        "Press \"New folder\": a row appears in the listing with a themed text box over it, exactly like "
                        + "Explorer. Type a name and press Enter to create it (an empty name uses \"New folder\", "
                        + "\"New folder (2)\", …); press Esc to cancel the row without closing the dialog; scrolling the "
                        + "list dismisses the pending row. Opens in a scratch temp folder so you can create freely.",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                    Wrap = true,
                }
            )
        );

        // The blocking, synchronous equivalents (separate window, nested message loop).
        var syncBtn = new Button { Text = "Open file (sync ThemedDialogs)", Variant = ButtonVariant.Secondary };
        syncBtn.Click += () =>
        {
            var path = ThemedDialogs.OpenFile();
            result.Text = "Result: " + (path ?? "(cancelled)");
        };
        stack.Add(Section("Synchronous", syncBtn));

        return stack;
    }
}
