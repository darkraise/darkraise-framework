namespace Darkraise.Win32UIDemo.Demos;

using System.Reflection;
using System.Runtime.InteropServices;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static partial class ToolWindowDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Tool windows",
            IconKind.SquareStack,
            () =>
                Page(
                    "Tool windows",
                    "Modeless, resizable windows that work beside their owner. The lifetime check opens an owner and a "
                        + "tool window, shows modals over both, switches theme and density, then closes the owner and "
                        + "checks that nothing was left behind.",
                    new ProbePage()
                )
        );
    }

    // Demo-only diagnostics: Window.LiveWindows is internal and the event's invocation list is private.
    private static IReadOnlyList<Window> LiveWindows() =>
        (IReadOnlyList<Window>)
            typeof(Window).GetProperty("LiveWindows", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    private static int TokenSubscribers() =>
        (typeof(ThemeManager).GetField("TokensChanged", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null) as Delegate)
            ?.GetInvocationList()
            .Length ?? 0;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowEnabled(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left,
            Top,
            Right,
            Bottom;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hWnd, out WindowRect rect);

    private static WindowDialog? _lastTool;

    // A tool window at its working size; a second one cascades 32 px from the one before it.
    private static WindowDialog OpenToolWindow(Window owner, string message)
    {
        var tool = new WindowDialog
        {
            IsModal = false,
            Resizable = true,
            Title = "Tool",
            Message = message,
            Buttons = null,
            InitialSize = new Size(1020, 720),
            MinimumSize = new Size(640, 400),
        };
        if (_lastTool is { Handle: var previous } last && previous != IntPtr.Zero && GetWindowRect(previous, out var rect))
        {
            tool.StartPosition = DialogStartPosition.Manual;
            tool.ManualPosition = ((int)(rect.Left / last.DpiScale) + 32, (int)(rect.Top / last.DpiScale) + 32);
        }
        tool.Show(owner);
        _lastTool = tool;
        return tool;
    }

    private static Task Hop()
    {
        var done = new TaskCompletionSource();
        MessageLoop.BeginInvoke(done.SetResult);
        return done.Task;
    }

    private static async Task Drain()
    {
        await Hop();
        await Hop();
    }

    private sealed class ProbePage : LPC.StackPanel, ICaptureStates
    {
        private readonly Label _result = new() { Text = "Lifetime check: not run", Wrap = true };
        private readonly Label _modality = new() { Text = "", Wrap = true };
        private bool _running;

        public ProbePage()
        {
            Gap = LPC.StackGap.Md;
            var run = new Button { Text = "Run lifetime check", Variant = ButtonVariant.Primary };
            run.Click += () => _ = RunAsync();
            var applicationModal = new Button { Text = "Modal over the main window (application scope)" };
            applicationModal.Click += () => _ = ShowApplicationModalAsync();
            var open = new Button { Text = "Open tool window" };
            open.Click += () =>
            {
                if (Window.MainWindow is { } main)
                    OpenToolWindow(main, "A tool window beside the main window. Open another to cascade it.");
            };
            var buttons = new LPC.WrapPanel { HSpacing = 8, VSpacing = 8 };
            buttons.Add(run);
            buttons.Add(open);
            buttons.Add(applicationModal);
            Add(buttons);
            Add(_result);
            Add(_modality);
        }

        // Opens a tool window beside the main window, then a modal that disables both until it closes.
        private static async Task ShowApplicationModalAsync()
        {
            if (Window.MainWindow is not { } main)
                return;
            OpenToolWindow(main, "A tool window beside the main window. It cannot be used while the modal is open.");
            await new WindowDialog
            {
                Title = "Application modal",
                Message = "The main window and the tool window both wait until this closes.",
                Buttons = DialogButtons.OK,
                ModalScope = DialogModalScope.Application,
            }.ShowAsync(main);
        }

        public IReadOnlyList<string> States { get; } = ["lifetime"];

        public Task EnterAsync(string state) => state == "lifetime" ? RunAsync() : Task.CompletedTask;

        private async Task RunAsync()
        {
            if (_running || Window.MainWindow is not { } main)
                return;
            _running = true;
            try
            {
                await CheckAsync(main);
            }
            catch (Exception ex)
            {
                _result.Text = $"Lifetime check: FAIL — {ex.GetType().Name}: {ex.Message}";
            }
            finally
            {
                _running = false;
            }
        }

        private async Task CheckAsync(Window main)
        {
            var baseline = LiveWindows().ToHashSet();
            int windowsBefore = baseline.Count;
            int tokensBefore = TokenSubscribers();
            var mode = ThemeManager.Mode;
            var density = ThemeManager.Density;
            var modality = new List<string>();

            var owner = new WindowDialog
            {
                IsModal = false,
                Resizable = true,
                Title = "Owner",
                Message = "Intermediate owner of the tool window.",
                Buttons = null,
            };
            owner.Show(main);
            await Drain();

            bool toolClosed = false;
            _lastTool = null;
            var tool = OpenToolWindow(owner, "A tool window owned by the intermediate owner.");
            tool.Closed += _ => toolClosed = true;
            await Drain();
            if (GetWindowRect(tool.Handle, out var opened))
                modality.Add(
                    $"tool window opened at {(int)Math.Round((opened.Right - opened.Left) / tool.DpiScale)}"
                        + $"x{(int)Math.Round((opened.Bottom - opened.Top) / tool.DpiScale)}"
                );
            var second = OpenToolWindow(owner, "A second tool window, cascaded from the first.");
            await Drain();
            if (GetWindowRect(second.Handle, out var cascaded))
                modality.Add(
                    $"second tool window cascaded by {(int)Math.Round((cascaded.Left - opened.Left) / tool.DpiScale)},"
                        + $"{(int)Math.Round((cascaded.Top - opened.Top) / tool.DpiScale)}"
                );

            await ShowAndCloseModal(tool, "Modal over the tool window");
            modality.Add($"after the tool's modal: demo {EnabledText(main)}, tool {EnabledText(tool)}");

            await ShowAndCloseModal(main, "Modal over the demo window");
            modality.Add($"after the demo's modal: demo {EnabledText(main)}, tool {EnabledText(tool)}");

            await ShowAndCloseModal(
                main,
                "Application modal",
                DialogModalScope.Application,
                () => modality.Add($"during an application modal: demo {EnabledText(main)}, tool {EnabledText(tool)}")
            );
            modality.Add($"after it: demo {EnabledText(main)}, tool {EnabledText(tool)}");

            ThemeManager.SetMode(mode == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark);
            await Drain();
            ThemeManager.SetMode(mode);
            await Drain();
            ThemeManager.SetDensity(density == Density.Compact ? Density.Comfortable : Density.Compact);
            await Drain();
            ThemeManager.SetDensity(density);
            await Drain();

            // MessageLoop drains callbacks queued during its own drain in the same pass, so hops alone return before
            // the posted WM_CLOSE is dispatched; wait for the close itself, bounded so a real leak still reports.
            var ownerClosed = new TaskCompletionSource();
            owner.Closed += _ => ownerClosed.TrySetResult();
            owner.Close();
            await Task.WhenAny(ownerClosed.Task, Task.Delay(5000));
            await Drain();

            var live = LiveWindows();
            int windowsAfter = live.Count;
            int tokensAfter = TokenSubscribers();
            var leftovers = live.Where(w => !baseline.Contains(w)).Select(w => $"window \"{w.Title}\"").ToList();
            if (!toolClosed)
                leftovers.Add("the tool window's Closed never fired");
            if (tokensAfter != tokensBefore)
                leftovers.Add($"{tokensAfter - tokensBefore} token subscriber(s) after closing the owner");

            string counts = $"live windows {windowsBefore}→{windowsAfter}, token subscribers {tokensBefore}→{tokensAfter}";
            _result.Text =
                windowsAfter == windowsBefore && tokensAfter == tokensBefore && toolClosed
                    ? $"Lifetime check: pass — {counts}"
                    : $"Lifetime check: FAIL — {counts}; left behind: {string.Join(", ", leftovers)}";
            _modality.Text = string.Join("; ", modality);
        }

        private static async Task ShowAndCloseModal(
            Window over,
            string title,
            DialogModalScope scope = DialogModalScope.Owner,
            Action? whileOpen = null
        )
        {
            var modal = new WindowDialog
            {
                Title = title,
                Message = "Closed by code.",
                Buttons = DialogButtons.OK,
                ModalScope = scope,
            };
            var shown = modal.ShowAsync(over);
            await Drain();
            whileOpen?.Invoke();
            modal.Close(DialogResult.OK);
            await shown;
            await Drain();
        }

        private static string EnabledText(Window window) => IsWindowEnabled(window.Handle) ? "enabled" : "disabled";
    }
}
