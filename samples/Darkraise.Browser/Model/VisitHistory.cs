using System.Globalization;

namespace Darkraise.Browser.Model;

/// <summary>A visit to a page.</summary>
/// <param name="Address">Its address.</param>
/// <param name="Title">The page's title, which may be empty; <see cref="DisplayText.Line"/> before it is shown.</param>
/// <param name="At">When it was visited.</param>
public sealed record Visit(string Address, string Title, DateTimeOffset At);

/// <summary>The visits of a day.</summary>
/// <param name="Day">The day, in the user's time.</param>
/// <param name="Title">What stands above it: "Today", "Yesterday" or "Monday, 7 December 2026".</param>
/// <param name="Visits">Its visits, the newest first.</param>
public sealed record VisitDay(DateOnly Day, string Title, IReadOnlyList<Visit> Visits);

/// <summary>
/// The web pages visited, in <c>history.json</c>: at most <see cref="MaxVisits"/> and <see cref="MaxAge"/>. Files of this computer
/// are in <see cref="RecentFiles"/> alone.
/// </summary>
public sealed class VisitHistory : ProfileStore
{
    // A page can set its title as often as it likes, and each one would write the file anew.
    private static readonly TimeSpan TitleTime = TimeSpan.FromSeconds(10);

    private readonly ProfileFile<IReadOnlyList<Visit>> _file;

    /// <summary>The most visits that are kept.</summary>
    public const int MaxVisits = 10_000;

    /// <summary>The longest address that is kept.</summary>
    public const int MaxAddress = 2048;

    /// <summary>Reads the visits and leaves out those that are too old.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">When a page is visited.</param>
    public VisitHistory(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("history.json", folder, writer, clock)
    {
        _file = new(FileName, folder, writer, [], Parse, Format);
        Items = Recent(_file.Read());
    }

    /// <summary>Gets how long a visit is kept: 90 days.</summary>
    public static TimeSpan MaxAge { get; } = TimeSpan.FromDays(90);

    /// <summary>Gets the visits, the newest first.</summary>
    public IReadOnlyList<Visit> Items { get; private set; }

    /// <summary>
    /// Notes a visit, once a page has loaded. The address visited last, as after a reload, only gets the new time and title.
    /// </summary>
    /// <param name="address">The address; one that is not http or https or is longer than <see cref="MaxAddress"/> is left out,
    /// and so are a user name and a password in it.</param>
    /// <param name="title">The title.</param>
    /// <param name="inPlaceOf">
    /// The visit that this one takes the place of: that of a page that went on by itself, without which a page that never stops doing so
    /// would push out all others. Null for none.
    /// </param>
    /// <returns>The visit; null when the address is not kept.</returns>
    public Visit? Add(string address, string title, Visit? inPlaceOf = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(title);
        if (Create(address, title, Clock.GetUtcNow()) is not { } visit)
            return null;
        Change(visits => Added(inPlaceOf is null ? visits : [.. visits.Where(other => !IsSame(other, inPlaceOf))], visit));
        return visit;
    }

    /// <summary>
    /// Gives the newest visit to an address its title, which a script may set after the load. One that comes later than ten seconds
    /// after the visit is left out.
    /// </summary>
    /// <param name="address">The address; one that was not visited changes nothing.</param>
    /// <param name="title">The title.</param>
    public void SetTitle(string address, string title)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(title);
        if (KeptText.WebAddress(address) is not { } kept || Items.FirstOrDefault(item => item.Address == kept) is not { } visit)
            return;
        title = KeptText.Title(title);
        if (title == visit.Title || (Clock.GetUtcNow() - visit.At).Duration() > TitleTime)
            return;
        Change(visits =>
        {
            for (int i = 0; i < visits.Count; i++)
                if (visits[i].Address == kept)
                    return [.. visits.Take(i), visits[i] with { Title = title }, .. visits.Skip(i + 1)];
            return visits;
        });
    }

    /// <summary>Gets the visits whose title or address has every word of a text, whatever its case, the newest first.</summary>
    /// <param name="text">The text; an empty one finds all.</param>
    /// <param name="count">The most to give.</param>
    /// <returns>The visits.</returns>
    public IReadOnlyList<Visit> Search(string text, int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = new SearchWords(text);
        return [.. Items.Where(visit => words.AreIn(visit.Title, visit.Address)).Take(count)];
    }

    /// <summary>Gets what <see cref="Search"/> finds, by the days of the user's time, the last day first.</summary>
    /// <param name="text">The text; an empty one finds all.</param>
    /// <param name="count">The most visits to give.</param>
    /// <returns>The days that have visits.</returns>
    public IReadOnlyList<VisitDay> SearchByDay(string text, int count)
    {
        DateOnly today = DayOf(Clock.GetUtcNow());
        return
        [
            .. Search(text, count)
                .GroupBy(visit => DayOf(visit.At))
                .OrderByDescending(day => day.Key)
                .Select(day => new VisitDay(day.Key, TitleOf(day.Key, today), [.. day.OrderByDescending(visit => visit.At)])),
        ];
    }

    /// <summary>Removes a visit.</summary>
    /// <param name="visit">The visit; one that is gone changes nothing.</param>
    public void Remove(Visit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        if (Items.Any(other => IsSame(other, visit)))
            Change(visits => [.. visits.Where(other => !IsSame(other, visit))]);
    }

    /// <summary>Removes all visits, and their file at once.</summary>
    /// <returns>A task that ends when the file is gone.</returns>
    public Task ClearAsync()
    {
        Items = [];
        Task gone = _file.DeleteAsync();
        RaiseChanged();
        return gone;
    }

    private static Visit? Create(string? address, string? title, DateTimeOffset at) =>
        address is { Length: <= MaxAddress } && KeptText.WebAddress(address) is { } kept && KeptText.Address(kept) is not null
            ? new Visit(kept, KeptText.Title(title), at)
            : null;

    // Another browser, or the page, may have given it a title since.
    private static bool IsSame(Visit one, Visit other) => one.At == other.At && one.Address == other.Address;

    private static List<Visit> Added(IReadOnlyList<Visit> visits, Visit visit) =>
        [visit, .. visits.Skip(visits.Count > 0 && visits[0].Address == visit.Address ? 1 : 0)];

    // One from the future stays: the clock was wrong then, or is now, and a wrong clock must not cost the user the history.
    private IReadOnlyList<Visit> Recent(IReadOnlyList<Visit> visits)
    {
        DateTimeOffset oldest = Clock.GetUtcNow() - MaxAge;
        return [.. visits.Where(visit => visit.At >= oldest).Take(MaxVisits)];
    }

    private DateOnly DayOf(DateTimeOffset time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, Clock.LocalTimeZone).DateTime);

    private static string TitleOf(DateOnly day, DateOnly today) =>
        (today.DayNumber - day.DayNumber) switch
        {
            0 => "Today",
            1 => "Yesterday",
            _ => day.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture),
        };

    private static IReadOnlyList<Visit>? Parse(byte[] bytes) =>
        ProfileJson.Read(bytes, ProfileJson.Files.ListVisit) is { } visits
            ? [.. visits.Select(visit => visit is null ? null : Create(visit.Address, visit.Title, visit.At)).OfType<Visit>()]
            : null;

    private static byte[] Format(IReadOnlyList<Visit> visits) => ProfileJson.Write([.. visits], ProfileJson.Files.ListVisit);

    private void Change(Func<IReadOnlyList<Visit>, IReadOnlyList<Visit>> change)
    {
        Items = Recent(change(Items));
        _file.Change(visits => Recent(change(visits)));
        RaiseChanged();
    }
}
