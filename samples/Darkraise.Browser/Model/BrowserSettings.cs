using System.Collections.Immutable;
using Darkraise.Web;
using Darkraise.Web.Networking;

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

    /// <summary>
    /// Gets whether the browser starts with the tabs of the last time (<see cref="LastSession"/>); else with the start page.
    /// </summary>
    public bool OpensLastTabs { get; init; }

    /// <summary>Gets the full path of the folder that downloads go to; null for the user's downloads folder.</summary>
    public string? DownloadFolder { get; init; }

    /// <summary>Gets whether each download asks where to save it.</summary>
    public bool AsksWhereToSave { get; init; }

    /// <summary>Gets whether the scripts of pages run.</summary>
    public bool RunsScripts { get; init; } = true;

    /// <summary>Gets whether servers are asked not to track.</summary>
    public bool SendsDoNotTrack { get; init; }

    /// <summary>Gets whether the authorities of the sites' certificates are asked which ones they have revoked.</summary>
    public bool ChecksRevocation { get; init; } = true;

    /// <summary>
    /// Gets whether <see cref="BrowserProfile.CloseAsync"/> clears the browsing data. The tabs are not kept then, whatever
    /// <see cref="OpensLastTabs"/> says.
    /// </summary>
    public bool ClearsOnExit { get; init; }

    /// <summary>Gets the colours.</summary>
    public BrowserTheme Theme { get; init; }
}

/// <summary>The settings, and the zoom of each site, in <c>settings.json</c>.</summary>
public sealed class BrowserSettings : ProfileStore
{
    /// <summary>The most sites whose zoom is kept.</summary>
    public const int MaxZooms = 1000;

    private const string Placeholder = "%s";

    private sealed record Content(SettingsValues Values, ImmutableDictionary<string, double> Zooms);

    private readonly ProfileFile<Content> _file;
    private Content _content;

    /// <summary>Reads the settings.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">The time.</param>
    public BrowserSettings(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("settings.json", folder, writer, clock)
    {
        var none = new Content(new SettingsValues(), ImmutableDictionary.Create<string, double>(StringComparer.Ordinal));
        _file = new(FileName, folder, writer, none, Parse, Format);
        _content = _file.Read();
    }

    /// <summary>Gets what is set now. A value in the file that is out of its range is the default.</summary>
    public SettingsValues Values => _content.Values;

    /// <summary>Changes settings: <c>settings.Change(now => now with { RunsScripts = false })</c>.</summary>
    /// <param name="change">Gives the new ones; the same ones change nothing.</param>
    public void Change(Func<SettingsValues, SettingsValues> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        SettingsValues before = Values;
        SettingsValues after = Sound(change(before));
        if (after != before)
            Change(content => content with { Values = Merged(content.Values, before, after) });
    }

    /// <summary>Gets the zoom of a site.</summary>
    /// <param name="address">The address of one of its pages, or the path of a file; all files are one site.</param>
    /// <returns>The zoom; 1 when the user has set none.</returns>
    public double ZoomOf(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return SiteOf(address) is { } site ? _content.Zooms.GetValueOrDefault(site, 1) : 1;
    }

    /// <summary>Sets the zoom of a site.</summary>
    /// <param name="address">The address of one of its pages, or the path of a file.</param>
    /// <param name="zoom">The zoom, held between <see cref="WebZoom.Minimum"/> and <see cref="WebZoom.Maximum"/>; 1 is not kept.</param>
    public void SetZoom(string address, double zoom)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (SiteOf(address) is not { } site || double.IsNaN(zoom))
            return;
        zoom = Math.Clamp(zoom, WebZoom.Minimum, WebZoom.Maximum);
        if (zoom != ZoomOf(address))
            Change(content =>
                content with
                {
                    Zooms = zoom == 1 ? content.Zooms.Remove(site) : Zoomed(content.Zooms, site, zoom),
                }
            );
    }

    /// <summary>Forgets the zoom of every site, whose names say where the user has been.</summary>
    public void ClearZooms()
    {
        if (!_content.Zooms.IsEmpty)
            Change(content => content with { Zooms = content.Zooms.Clear() });
    }

    /// <summary>Gets whether a text can be the address of the user's own search: http or https, with one <c>%s</c> after the host.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Whether it can.</returns>
    public static bool IsSearchAddress(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int place = text.IndexOf(Placeholder, StringComparison.Ordinal);
        if (place < 0 || text.IndexOf(Placeholder, place + 1, StringComparison.Ordinal) >= 0 || text.Length > 2048)
            return false;
        if (text.Any(char.IsWhiteSpace) || KeptText.WebAddress(text) != text)
            return false;
        int host = text.IndexOf("//", StringComparison.Ordinal) + 2;
        int end = text.AsSpan(host).IndexOfAny("/?#");
        return end >= 0 && place > host + end;
    }

    // Each browser that uses the profile changes only what its user changed there.
    private static SettingsValues Merged(SettingsValues now, SettingsValues before, SettingsValues after)
    {
        T Pick<T>(Func<SettingsValues, T> value) =>
            value(EqualityComparer<T>.Default.Equals(value(before), value(after)) ? now : after);
        return new SettingsValues
        {
            Search = Pick(values => values.Search),
            SearchAddress = Pick(values => values.SearchAddress),
            OpensLastTabs = Pick(values => values.OpensLastTabs),
            DownloadFolder = Pick(values => values.DownloadFolder),
            AsksWhereToSave = Pick(values => values.AsksWhereToSave),
            RunsScripts = Pick(values => values.RunsScripts),
            SendsDoNotTrack = Pick(values => values.SendsDoNotTrack),
            ChecksRevocation = Pick(values => values.ChecksRevocation),
            ClearsOnExit = Pick(values => values.ClearsOnExit),
            Theme = Pick(values => values.Theme),
        };
    }

    private static SettingsValues Sound(SettingsValues values) =>
        values with
        {
            Search = Enum.IsDefined(values.Search) ? values.Search : default,
            SearchAddress = values.SearchAddress is { } address && IsSearchAddress(address.Trim()) ? address.Trim() : "",
            DownloadFolder = values.DownloadFolder is { } folder && LocalPath.IsFolder(folder) ? folder : null,
            Theme = Enum.IsDefined(values.Theme) ? values.Theme : default,
        };

    // http and https of a host look the same to the user.
    private static string? SiteOf(string address)
    {
        if (LocalPath.Is(address) || LocalPath.Of(address) is not null)
            return "file";
        WebOrigin origin = WebOrigin.Of(address);
        return origin.IsOpaque || origin.Host.Length > 255 ? null : origin.Host;
    }

    private static ImmutableDictionary<string, double> Zoomed(ImmutableDictionary<string, double> zooms, string site, double zoom)
    {
        if (zooms.Count >= MaxZooms && !zooms.ContainsKey(site))
            zooms = zooms.Remove(zooms.Keys.First());
        return zooms.SetItem(site, zoom);
    }

    private static Content? Parse(byte[] bytes)
    {
        if (ProfileJson.Read(bytes, ProfileJson.Files.SettingsFile) is not { } file)
            return null;
        var values = new SettingsValues();
        values = values with
        {
            Search = Named(file.Search, values.Search),
            SearchAddress = file.SearchAddress ?? values.SearchAddress,
            OpensLastTabs = file.OpensLastTabs ?? values.OpensLastTabs,
            DownloadFolder = file.DownloadFolder,
            AsksWhereToSave = file.AsksWhereToSave ?? values.AsksWhereToSave,
            RunsScripts = file.RunsScripts ?? values.RunsScripts,
            SendsDoNotTrack = file.SendsDoNotTrack ?? values.SendsDoNotTrack,
            ChecksRevocation = file.ChecksRevocation ?? values.ChecksRevocation,
            ClearsOnExit = file.ClearsOnExit ?? values.ClearsOnExit,
            Theme = Named(file.Theme, values.Theme),
        };
        return new Content(
            Sound(values),
            (file.Zooms ?? [])
                .Where(zoom => zoom.Value is >= WebZoom.Minimum and <= WebZoom.Maximum && zoom.Key.Length <= 255)
                .Take(MaxZooms)
                .ToImmutableDictionary(StringComparer.Ordinal)
        );
    }

    private static byte[] Format(Content content) =>
        ProfileJson.Write(
            new SettingsFile(
                content.Values.Search.ToString(),
                content.Values.SearchAddress,
                content.Values.OpensLastTabs,
                content.Values.DownloadFolder,
                content.Values.AsksWhereToSave,
                content.Values.RunsScripts,
                content.Values.SendsDoNotTrack,
                content.Values.ChecksRevocation,
                content.Values.ClearsOnExit,
                content.Values.Theme.ToString(),
                content.Zooms.IsEmpty ? null : new Dictionary<string, double>(content.Zooms)
            ),
            ProfileJson.Files.SettingsFile
        );

    private static T Named<T>(string? name, T other)
        where T : struct, Enum => Enum.TryParse(name, ignoreCase: true, out T value) && Enum.IsDefined(value) ? value : other;

    private void Change(Func<Content, Content> change)
    {
        _content = change(_content);
        _file.Change(change);
        RaiseChanged();
    }
}
