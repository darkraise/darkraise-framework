namespace Darkraise.Browser.Model;

/// <summary>Where a text that is no address is searched for.</summary>
public enum SearchEngine
{
    /// <summary>duckduckgo.com.</summary>
    DuckDuckGo,

    /// <summary>google.com.</summary>
    Google,

    /// <summary>bing.com.</summary>
    Bing,

    /// <summary><see cref="SettingsValues.SearchAddress"/>.</summary>
    Custom,
}

/// <summary>The colours of the browser and what pages are told of them.</summary>
public enum BrowserTheme
{
    /// <summary>As the system has it.</summary>
    System,

    /// <summary>Light.</summary>
    Light,

    /// <summary>Dark.</summary>
    Dark,
}

/// <summary>What the user has set.</summary>
public sealed record SettingsValues
{
    /// <summary>Gets where texts are searched for.</summary>
    public SearchEngine Search { get; init; }

    /// <summary>
    /// Gets the address of <see cref="SearchEngine.Custom"/>, with <c>%s</c> where the text goes; see
    /// <see cref="BrowserSettings.IsSearchAddress"/>. DuckDuckGo is used while it is none.
    /// </summary>
    public string SearchAddress { get; init; } = "";

    /// <summary>Gets the full path of the folder that downloads go to; null for the user's downloads folder.</summary>
    public string? DownloadFolder { get; init; }

    /// <summary>Gets whether each download asks where to save it.</summary>
    public bool AsksWhereToSave { get; init; }

    /// <summary>Gets whether the scripts of pages run.</summary>
    public bool RunsScripts { get; init; } = true;

    /// <summary>Gets whether servers are asked not to track.</summary>
    public bool SendsDoNotTrack { get; init; }

    /// <summary>Gets the colours.</summary>
    public BrowserTheme Theme { get; init; }
}

/// <summary>The settings, in <c>settings.json</c>.</summary>
public sealed class BrowserSettings : ProfileStore
{
    /// <summary>Reads the settings.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">The time.</param>
    public BrowserSettings(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("settings.json", folder, writer, clock) { }

    /// <summary>Gets what is set now. A value in the file that is out of its range is the default.</summary>
    public SettingsValues Values { get; private set; } = new();

    /// <summary>Changes settings: <c>settings.Change(now => now with { RunsScripts = false })</c>.</summary>
    /// <param name="change">Gives the new ones; the same ones change nothing.</param>
    public void Change(Func<SettingsValues, SettingsValues> change) => throw new NotImplementedException();

    /// <summary>Gets whether a text can be the address of the user's own search: http or https, with one <c>%s</c> after the host.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it can.</returns>
    public static bool IsSearchAddress(string text) => throw new NotImplementedException();
}
