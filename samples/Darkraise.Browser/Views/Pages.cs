using System.Globalization;
using Darkraise.Browser.Model;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Browser.Views;

/// <summary>The bookmarks, in the user's order.</summary>
internal sealed class BookmarksPage(BrowserSession session, Action<Bookmark, Control> edit, Button more, TimeProvider clock)
    : ListPage<Bookmark>("Bookmarks", IconKind.Bookmark, more)
{
    protected override (string Text, string Hint) Nothing =>
        ("No bookmarks yet", "The star in the address bar keeps the page you are on.");

    protected override IReadOnlyList<Bookmark> Find(string text) =>
        [.. session.Profile.Bookmarks.Items.Where(item => Has(text, item.Title, item.Address))];

    protected override Record RecordOf(Bookmark item)
    {
        string address = DisplayText.Address(item.Address);
        return new Record(
            StartPage.IconOf(item.Address),
            DisplayText.Line(item.Title) is { Length: > 0 } title ? title : address,
            address
        );
    }

    protected override object KeyOf(Bookmark item) => item.Address;

    protected override void Open(Bookmark item) => session.Active?.Go(item.Address);

    protected override void Remove(Bookmark item) => session.Profile.Bookmarks.Remove(item);

    protected override IReadOnlyList<MenuItem> MenuOf(Bookmark item)
    {
        Bookmarks bookmarks = session.Profile.Bookmarks;
        int at = Enumerable.Range(0, bookmarks.Items.Count).FirstOrDefault(i => bookmarks.Items[i] == item, -1);
        return
        [
            Menus.Item("Open", null, () => Open(item)),
            Menus.Item("Open in new tab", IconKind.ExternalLink, () => session.OpenTab(activate: false).Go(item.Address)),
            MenuItem.Separator(),
            Menus.Item("Edit...", IconKind.Pencil, () => edit(item, Rows)),
            Menus.Item("Copy address", IconKind.Copy, () => session.Host.Copy(item.Address)),
            Menus.Item("Move up", IconKind.ArrowUp, () => bookmarks.Move(item, at - 1), at > 0),
            Menus.Item(
                "Move down",
                IconKind.ArrowDown,
                () => bookmarks.Move(item, at + 1),
                at >= 0 && at < bookmarks.Items.Count - 1
            ),
            MenuItem.Separator(),
            Menus.Item("Remove", IconKind.Trash2, () => Remove(item), shortcut: "Delete"),
        ];
    }

    /// <summary>Adds the bookmarks of a file that this browser or another one has written.</summary>
    public async Task ImportAsync()
    {
        if (await session.Host.PickFileAsync() is not { } path)
            return;
        try
        {
            IReadOnlyList<Bookmark> read = await Task.Run(() =>
            {
                using FileStream file = File.OpenRead(path);
                return BookmarkFile.Read(file, clock);
            });
            session.Host.Post(() =>
            {
                int added = session.Profile.Bookmarks.Import(read);
                session.Host.Notify(
                    read.Count == 0 ? "This file has no bookmarks"
                        : added == 0 ? "All bookmarks of this file are here already"
                        : added == 1 ? "1 bookmark was added"
                        : $"{added} bookmarks were added",
                    isError: read.Count == 0
                );
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            session.Host.Post(() => session.Host.Notify("The file could not be read. Nothing was added.", isError: true));
        }
    }

    /// <summary>Writes the bookmarks to a file that other browsers read.</summary>
    public async Task ExportAsync()
    {
        if (await session.Host.PickPlaceAsync(session.Host.DownloadsFolder, "bookmarks.html") is not { } path)
            return;
        byte[] content = BookmarkFile.Write(session.Profile.Bookmarks.Items);
        string note = "The bookmarks were exported";
        bool isError = false;
        try
        {
            await Task.Run(() => File.WriteAllBytes(path, content));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (note, isError) = ("The bookmarks could not be written there.", true);
        }
        session.Host.Post(() => session.Host.Notify(note, isError));
    }
}

/// <summary>A row of the history: a visit, or the day of those below it.</summary>
internal sealed record HistoryRow(Visit? Visit, string Day = "");

/// <summary>The pages visited, the newest first, below their days.</summary>
internal sealed class HistoryPage(BrowserSession session, Button clear, TimeProvider clock)
    : ListPage<HistoryRow>("History", IconKind.History, clear)
{
    protected override (string Text, string Hint) Nothing =>
        ("No history yet", $"Web pages you visit are kept here for {VisitHistory.MaxAge.Days} days, on this computer alone.");

    protected override IReadOnlyList<HistoryRow> Find(string text) =>
        [
            .. session
                .Profile.History.SearchByDay(text, VisitHistory.MaxVisits)
                .SelectMany(day => day.Visits.Select(visit => new HistoryRow(visit)).Prepend(new HistoryRow(null, day.Title))),
        ];

    protected override Record RecordOf(HistoryRow item)
    {
        if (item.Visit is not { } visit)
            return new Record(IconKind.Calendar, item.Day, "") { IsHeading = true };
        string address = DisplayText.Address(visit.Address);
        return new Record(
            IconKind.Globe,
            DisplayText.Line(visit.Title) is { Length: > 0 } title ? title : address,
            address,
            TimeZoneInfo.ConvertTime(visit.At, clock.LocalTimeZone).ToString("HH:mm", CultureInfo.InvariantCulture)
        );
    }

    // Its title may come later.
    protected override object KeyOf(HistoryRow item) => item.Visit is { } visit ? (visit.Address, visit.At) : item;

    protected override void Open(HistoryRow item)
    {
        if (item.Visit is { } visit)
            session.Active?.Go(visit.Address);
    }

    protected override void Remove(HistoryRow item)
    {
        if (item.Visit is { } visit)
            session.Profile.History.Remove(visit);
    }

    protected override IReadOnlyList<MenuItem> MenuOf(HistoryRow item) =>
        item.Visit is not { } visit
            ? []
            :
            [
                Menus.Item("Open", null, () => Open(item)),
                Menus.Item("Open in new tab", IconKind.ExternalLink, () => session.OpenTab(activate: false).Go(visit.Address)),
                Menus.Item("Copy address", IconKind.Copy, () => session.Host.Copy(visit.Address)),
                MenuItem.Separator(),
                Menus.Item("Remove", IconKind.Trash2, () => Remove(item), shortcut: "Delete"),
            ];
}

/// <summary>The downloads, the newest first.</summary>
internal sealed class DownloadsPage(BrowserSession session, Button clear, TimeProvider clock)
    : ListPage<DownloadItem>("Downloads", IconKind.Download, clear)
{
    protected override (string Text, string Hint) Nothing => ("No downloads yet", "Files you save are listed here.");

    protected override IReadOnlyList<DownloadItem> Find(string text) =>
        [.. session.Profile.Downloads.Items.Where(item => Has(text, item.Name, item.Address))];

    protected override Record RecordOf(DownloadItem item) =>
        new(
            item.State switch
            {
                DownloadState.Finished => IconKind.FileText,
                DownloadState.Running => IconKind.Download,
                _ => IconKind.CircleAlert,
            },
            DisplayText.Line(item.Name),
            DetailOf(item),
            When(item.Ended ?? item.Started)
        )
        {
            Progress = item is { State: DownloadState.Running, BytesExpected: > 0 and var expected }
                ? (double)item.BytesReceived / expected
                : null,
            IsFailure = item.State == DownloadState.Failed,
        };

    protected override void Open(DownloadItem item) => _ = OpenAsync(item);

    protected override void Remove(DownloadItem item)
    {
        if (item.State == DownloadState.Running)
            session.Profile.Downloads.Cancel(item);
        else
            session.Profile.Downloads.Remove(item);
    }

    protected override IReadOnlyList<MenuItem> MenuOf(DownloadItem item)
    {
        bool isFinished = item.State == DownloadState.Finished;
        return
        [
            Menus.Item("Open", null, () => Open(item), isFinished),
            Menus.Item("Show in folder", IconKind.FolderOpen, () => Tell(session.Host.ShowInFolder(item.Path)), isFinished),
            Menus.Item("Copy address", IconKind.Copy, () => session.Host.Copy(item.Address)),
            MenuItem.Separator(),
            item.State == DownloadState.Running
                ? Menus.Item("Cancel", IconKind.X, () => Remove(item), shortcut: "Delete")
                : Menus.Item("Remove from the list", IconKind.Trash2, () => Remove(item), shortcut: "Delete"),
        ];
    }

    internal static string DetailOf(DownloadItem item)
    {
        string host = DisplayText.Host(item.Address);
        string from = host.Length > 0 ? $" from {host}" : "";
        return item.State switch
        {
            DownloadState.Running => Bytes(item.BytesReceived)
                + (item.BytesExpected is { } all ? $" of {Bytes(all)}" : "")
                + (item.BytesPerSecond > 0 ? $", {Bytes((long)item.BytesPerSecond)}/s" : "")
                + (item.Remaining is { } remaining ? $", {Left(remaining)}" : ""),
            DownloadState.Finished => Bytes(item.BytesReceived) + from,
            DownloadState.Cancelled => $"Cancelled{from}",
            _ => DisplayText.Line(item.Reason ?? "The download failed."),
        };
    }

    internal static string Bytes(long count)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = count;
        int unit = 0;
        for (; value >= 1000 && unit < units.Length - 1; unit++)
            value /= 1024;
        return value.ToString(unit == 0 || value >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    // The time alone for today; else the date before it.
    private string When(DateTimeOffset at)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(at, clock.LocalTimeZone);
        string format = local.Date == clock.GetLocalNow().Date ? "HH:mm" : "yyyy-MM-dd HH:mm";
        return local.ToString(format, CultureInfo.InvariantCulture);
    }

    private static string Left(TimeSpan time) =>
        time.TotalSeconds < 60 ? $"{Math.Max(1, Math.Ceiling(time.TotalSeconds))} s left"
        : time.TotalMinutes < 60 ? $"{Math.Ceiling(time.TotalMinutes)} min left"
        : $"{Math.Floor(time.TotalHours)} h {time.Minutes} min left";

    private async Task OpenAsync(DownloadItem item)
    {
        if (item.State != DownloadState.Finished)
            return;
        string file = $"\"{DisplayText.Line(item.Name)}\"";
        if (DisplayText.Site(item.Address) is { Length: > 0 } site)
            file += $" from {site}";
        if (
            !item.IsDocument
            && !await (
                item.IsProgram
                    ? session.Host.ConfirmAsync(
                        "Run this file?",
                        $"{file} is a program or can start one. It can change this computer and read your files. Run it only if you "
                            + "trust where it comes from.",
                        "Run"
                    )
                    : session.Host.ConfirmAsync(
                        "Open this file?",
                        $"This browser does not know what kind of file {file} is. Another program opens it, and may do what it says. "
                            + "Open it only if you trust where it comes from.",
                        "Open"
                    )
            )
        )
            return;
        Tell(session.Host.OpenFile(item.Path));
    }

    private void Tell(string? failure)
    {
        if (failure is not null)
            session.Host.Notify(failure, isError: true);
    }
}
