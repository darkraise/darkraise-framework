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

    /// <summary>A nested scratch directory deep enough that the breadcrumb collapses, so the reserved
    /// click-to-edit tail is exercised in the case where it actually matters.</summary>
    private static string PathEditPlayground()
    {
        var dir = Path.Combine(
            Path.GetTempPath(),
            "Darkraise.Win32UIDemo",
            "path-edit-playground",
            "Projects",
            "Darkraise",
            "Screenshots 2026"
        );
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
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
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

        // A list-returning trigger needs its own wiring rather than a Trigger overload: the result is
        // joined for display instead of shown as a single path.
        Button TriggerMany(string text, System.Func<Window, Task<IReadOnlyList<string>?>> show)
        {
            var btn = new Button { Text = text, Variant = ButtonVariant.Outline };
            btn.Click += () =>
            {
                var host = HostOf(btn);
                if (host is null)
                    return;
                _ = RunAsync(host);

                async Task RunAsync(Window h)
                {
                    var paths = await show(h);
                    MessageLoop.BeginInvoke(() =>
                        result.Text = "Result: " + (paths is { Count: > 0 } ? string.Join(", ", paths) : "(cancelled)")
                    );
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
                    Trigger("Open folder", h => FileDialogs.OpenFolderAsync(h, presentation: Presentation())),
                    TriggerMany(
                        "Open files (multi)",
                        h => FileDialogs.OpenFilesAsync(h, "Text (*.txt)|*.txt|All files|*.*", presentation: Presentation())
                    )
                ),
                new Label
                {
                    Text =
                        "Navigate to an empty folder to see the empty-state overlay. The \"..\" (parent) row remains clickable "
                        + "to navigate up the tree. The search box filters by substring, or by wildcard pattern when the "
                        + "query contains * or ? (e.g. *.png, report?.txt).",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                },
                new Label
                {
                    Text =
                        "\"Open files (multi)\" lets you Ctrl-click to add rows or Shift-click to select a range: the "
                        + "preview pane swaps the single-file image/icon for a stacked file glyph, the count (\"N files "
                        + "selected\"), and their combined size — never a leftover preview of whichever file was clicked "
                        + "last. Narrowing the selection back down to one file restores the normal single-file preview.",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                    Wrap = true,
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
                        "Press \"New folder\": a row appears in the listing with the built-in TextBox opened over it, "
                        + "exactly like Explorer — the same rounded, sunken field you get anywhere else, filling the row "
                        + "and centring its text vertically, not a squared-off box grafted onto the list. Type a name and "
                        + "press Enter to create it (an empty name uses \"New folder\", \"New folder (2)\", …); press Esc "
                        + "to cancel the row without closing the dialog; scrolling or resizing the list dismisses the "
                        + "pending row. Opens in a scratch temp folder so you can create freely.",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                    Wrap = true,
                },
                new Label
                {
                    Text =
                        "The field owns every press inside it: click between two characters to move the caret, or "
                        + "right-click for its own Cut / Copy / Paste / Select all menu — neither selects the row behind "
                        + "it nor ends the edit. Clicking any other row commits the name, Explorer-style.",
                    TextColor = ThemeColor.Muted,
                    FontSizeKind = FontSize.Sm,
                    Wrap = true,
                }
            )
        );

        stack.Add(
            Section(
                "Address-bar path editing",
                Row(
                    Trigger(
                        "Open file (deep path)",
                        h => FileDialogs.OpenFileAsync(h, initialDir: PathEditPlayground(), presentation: Presentation())
                    )
                ),
                new Label
                {
                    Text =
                        "Click the empty space to the right of the breadcrumb chips — the cursor turns into an I-beam — "
                        + "and the address bar becomes a text box holding the current path. Type or paste a folder to "
                        + "navigate there, or a file to pick it (Save mode fills the file-name box instead); quoted paths "
                        + "from Explorer's \"Copy as path\" work as-is. Enter commits, Esc or clicking away restores the "
                        + "breadcrumb, and a path that does not exist keeps the box open so you can fix it. The tail stays "
                        + "clickable even when the path is deep enough to collapse to \"This PC › … › folder\".",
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
