using System.Net.NetworkInformation;
using Darkraise.Browser.Model;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Browser.Platform;

/// <summary>The computer of a browser that has a window.</summary>
internal sealed class WindowHost : IBrowserHost, IDisposable
{
    private const string PageFiles = "Web pages (*.html;*.htm;*.xhtml;*.svg)|*.html;*.htm;*.xhtml;*.svg|All files (*.*)|*.*";

    // The left, the right and the middle button, Enter and the space bar.
    private static readonly int[] AnsweringKeys = [0x01, 0x02, 0x04, 0x0D, 0x20];

    private readonly Window _window;
    private readonly Action<Action> _post;
    private ContextMenu? _menu;

    public WindowHost(Window window, Action<Action> post)
    {
        (_window, _post) = (window, post);
        NetworkChange.NetworkAvailabilityChanged += OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;
    }

    public event Action? CameOnline;

    public string DownloadsFolder => UserFolders.Downloads;

    public bool IsInputDown => AnsweringKeys.Any(Window.IsKeyDown);

    public void Post(Action action) => _post(action);

    public string? Open(ProgramAddress address) => Shell.Open(address, _window.Handle);

    public string? OpenFile(string path) => Shell.OpenFile(path, _window.Handle);

    public string? ShowInFolder(string path) => Shell.ShowInFolder(path);

    public Task<string?> PickFileAsync() => FileDialogs.OpenFileAsync(_window, PageFiles);

    public Task<string?> PickPlaceAsync(string folder, string name) =>
        FileDialogs.SaveFileAsync(_window, "All files (*.*)|*.*", folder, name);

    public Task<string?> PickFolderAsync(string folder) => FileDialogs.OpenFolderAsync(_window, folder);

    public async Task<bool> ConfirmAsync(string title, string message, string yes)
    {
        var dialog = new WindowDialog
        {
            Title = title,
            Message = message,
            Buttons = DialogButtons.OKCancel,
            ConfirmText = yes,
        };
        return await dialog.ShowAsync(_window) == DialogResult.OK;
    }

    public Task TellAsync(string title, string message) =>
        new WindowDialog
        {
            Title = title,
            Message = message,
            Buttons = DialogButtons.OK,
            ConfirmText = "Close",
        }.ShowAsync(_window);

    public void Notify(string message, bool isError) =>
        Toast.Show(_window, message, isError ? SemanticVariant.Destructive : SemanticVariant.Default);

    public void Copy(string text)
    {
        if (!Clipboard.TrySetText(text))
            Notify("The clipboard is in use by another program. Nothing was copied.", isError: true);
    }

    public void ShowMenu(IReadOnlyList<MenuItem> items, Control at, bool atPointer)
    {
        _menu?.Close();
        var menu = new ContextMenu();
        menu.Items.AddRange(items);
        menu.Closed += () =>
        {
            if (_menu == menu)
                _menu = null;
        };
        _menu = menu;
        if (atPointer)
            menu.ShowAtPointer(at);
        else
            menu.ShowAtControl(at);
    }

    public void Dispose()
    {
        NetworkChange.NetworkAvailabilityChanged -= OnAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        _menu?.Dispose();
    }

    private void OnAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable)
            _post(() => CameOnline?.Invoke());
    }

    private void OnAddressChanged(object? sender, EventArgs e)
    {
        if (NetworkInterface.GetIsNetworkAvailable())
            _post(() => CameOnline?.Invoke());
    }
}
