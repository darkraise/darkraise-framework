namespace Darkraise.Browser.Model;

/// <summary>The tabs of a window (<see cref="BrowserWindowModel.TakeSession"/>).</summary>
/// <param name="Tabs">The addresses of the tabs, in their order, without empty ones.</param>
/// <param name="Active">The place of the one that was shown, or of its neighbour when that one was empty.</param>
/// <param name="Closed">The addresses of the tabs that were closed, the last one last.</param>
public sealed record Session(IReadOnlyList<string> Tabs, int Active, IReadOnlyList<string> Closed)
{
    /// <summary>Gets that of no tabs.</summary>
    public static Session None { get; } = new([], 0, []);

    /// <summary>Gets whether the browser ended as the user wanted; false while it runs and after it broke off.</summary>
    public bool HasEnded { get; init; }

    internal bool IsSame(Session other) =>
        Active == other.Active
        && HasEnded == other.HasEnded
        && Tabs.SequenceEqual(other.Tabs)
        && Closed.SequenceEqual(other.Closed);
}

/// <summary>The tabs of the last time, in <c>session.json</c>, for the start and for "Reopen closed tab".</summary>
public sealed class LastSession : ProfileStore
{
    /// <summary>The most tabs that are kept.</summary>
    public const int MaxTabs = 200;

    private readonly ProfileFile<Session> _file;
    private Session _now;

    /// <summary>Reads the tabs.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes them.</param>
    /// <param name="clock">The time.</param>
    public LastSession(IProfileFolder folder, ProfileWriter writer, TimeProvider clock)
        : base("session.json", folder, writer, clock)
    {
        _file = new(
            FileName,
            folder,
            writer,
            Session.None,
            Parse,
            session => ProfileJson.Write(session, ProfileJson.Files.Session)
        );
        Before = _now = _file.Read();
    }

    /// <summary>Gets the tabs with which the browser ended the last time. It stays as it was read.</summary>
    public Session Before { get; private set; }

    /// <summary>
    /// Gets whether the browser broke off the last time with tabs open. One of them may be why, so the window asks before it opens
    /// them again.
    /// </summary>
    public bool HasBrokenOff => Before is { HasEnded: false, Tabs.Count: > 0 };

    /// <summary>Has the tabs written soon. The window calls it when a tab came, went, moved or went to another address.</summary>
    /// <param name="session">The tabs; the same ones as last time are not written again.</param>
    public void Save(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        session = Sound(session) with { HasEnded = false };
        if (session.IsSame(_now))
            return;
        _now = session;
        _file.Change(_ => session);
    }

    /// <summary>Notes that the browser ends as the user wants. The next <see cref="Save"/> takes that back.</summary>
    internal void End()
    {
        if (_now.HasEnded)
            return;
        Session session = _now = _now with { HasEnded = true };
        _file.Change(_ => session);
    }

    /// <summary>Forgets the tabs of the last time, and deletes their file at once.</summary>
    /// <returns>A task that ends when the file is gone.</returns>
    internal Task ClearAsync()
    {
        Before = _now = Session.None;
        return _file.DeleteAsync();
    }

    private static Session Sound(Session session)
    {
        string[] tabs = [.. (session.Tabs ?? []).Select(address => KeptText.Address(address)).OfType<string>().Take(MaxTabs)];
        return new Session(
            tabs,
            Math.Clamp(session.Active, 0, Math.Max(0, tabs.Length - 1)),
            [
                .. (session.Closed ?? [])
                    .Select(address => KeptText.Address(address))
                    .OfType<string>()
                    .TakeLast(BrowserWindowModel.MaxClosed),
            ]
        )
        {
            HasEnded = session.HasEnded,
        };
    }

    private static Session? Parse(byte[] bytes) =>
        ProfileJson.Read(bytes, ProfileJson.Files.Session) is { } session ? Sound(session) : null;
}
