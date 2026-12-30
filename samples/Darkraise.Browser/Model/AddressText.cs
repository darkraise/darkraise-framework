namespace Darkraise.Browser.Model;

/// <summary>What a typed text is.</summary>
public enum AddressKind
{
    /// <summary>The address of a web page.</summary>
    Web,

    /// <summary>Words to search for.</summary>
    Search,

    /// <summary>A file of this computer.</summary>
    File,
}

/// <summary>Where a typed text leads.</summary>
/// <param name="Kind">What the text is.</param>
/// <param name="Address">Where to go: an http or https address, or the full path of a file. Of a search it is that of its results.</param>
/// <param name="Fallback">
/// The http address to go to when nothing answers at <paramref name="Address"/>, for a text without a scheme; null for any
/// other. <see cref="BrowserTab.Fail"/> decides when.
/// </param>
public sealed record AddressTarget(AddressKind Kind, string Address, string? Fallback = null);

/// <summary>Reads what the user typed or pasted into the address bar or the search box, dropped, or gave on the command line.</summary>
public static class AddressText
{
    /// <summary>
    /// Gets where a text leads. It is an address when it has no space and a scheme the browser opens (http, https, file), or is
    /// a host name with a dot, a port or <c>localhost</c>; a path of this computer is a file, spaces and all; everything else
    /// is a search, <c>javascript:</c> and <c>data:</c> included. A path to another computer is a search too.
    /// </summary>
    /// <param name="text">The text, line breaks of a paste included.</param>
    /// <param name="settings">Which search the user wants.</param>
    /// <returns>Where it leads, or null when there is no text.</returns>
    public static AddressTarget? Read(string text, SettingsValues settings) => throw new NotImplementedException();
}
