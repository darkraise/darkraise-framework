using Darkraise.Browser.Model;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Browser.Platform;

/// <summary>What the browser asks of the computer and of the user outside its window. All of it belongs to the window's thread.</summary>
internal interface IBrowserHost
{
    /// <summary>Raised when the computer may have come online.</summary>
    event Action? CameOnline;

    /// <summary>Gets the user's downloads folder.</summary>
    string DownloadsFolder { get; }

    /// <summary>Gets whether a menu that <see cref="ShowMenu"/> opened is still open.</summary>
    bool IsMenuOpen { get; }

    /// <summary>Runs something on the window's thread later.</summary>
    void Post(Action action);

    /// <summary>Hands an address to the program that opens its scheme.</summary>
    /// <returns>Why not, in a sentence; null when it was done.</returns>
    string? Open(ProgramAddress address);

    /// <summary>Opens a file with its program. The user has asked for it.</summary>
    /// <returns>Why not, in a sentence; null when it was done.</returns>
    string? OpenFile(string path);

    /// <summary>Shows a file in its folder.</summary>
    /// <returns>Why not, in a sentence; null when it was done.</returns>
    string? ShowInFolder(string path);

    /// <summary>Asks for a page to open.</summary>
    Task<string?> PickFileAsync();

    /// <summary>Asks where to save a file.</summary>
    Task<string?> PickPlaceAsync(string folder, string name);

    /// <summary>Asks for a folder.</summary>
    Task<string?> PickFolderAsync(string folder);

    /// <summary>Asks a question of the browser itself.</summary>
    Task<bool> ConfirmAsync(string title, string message, string yes);

    /// <summary>Tells something of the browser itself, until the user closes it.</summary>
    Task TellAsync(string title, string message);

    /// <summary>Tells something in passing.</summary>
    void Notify(string message, bool isError);

    /// <summary>Puts a text on the clipboard.</summary>
    void Copy(string text);

    /// <summary>Opens a menu below a control, or at the pointer.</summary>
    void ShowMenu(IReadOnlyList<MenuItem> items, Control at, bool atPointer);
}
