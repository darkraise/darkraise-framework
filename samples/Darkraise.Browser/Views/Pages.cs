using System.Globalization;
using Darkraise.Browser.Model;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Browser.Views;

/// <summary>The bookmarks, in the user's order.</summary>
internal sealed class BookmarksPage(BrowserSession session, Action<Bookmark, Control> edit)
    : ListPage<Bookmark>("Bookmarks", IconKind.Bookmark)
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
}

/// <summary>The pages visited, the newest first.</summary>
internal sealed class HistoryPage(BrowserSession session, Button clear, TimeProvider clock)
    : ListPage<Visit>("History", IconKind.History, clear)
{
    protected override (string Text, string Hint) Nothing =>
        ("No history yet", $"Web pages you visit are kept here for {VisitHistory.MaxAge.Days} days, on this computer alone.");

    protected override IReadOnlyList<Visit> Find(string text) =>
        text.Length == 0 ? session.Profile.History.Items : session.Profile.History.Search(text, VisitHistory.MaxVisits);

    protected override Record RecordOf(Visit item)
    {
        string address = DisplayText.Address(item.Address);
        return new Record(
            IconKind.Globe,
            DisplayText.Line(item.Title) is { Length: > 0 } title ? title : address,
            address,
            When(item.At, clock)
        );
    }

    protected override void Open(Visit item) => session.Active?.Go(item.Address);

    protected override void Remove(Visit item) => session.Profile.History.Remove(item);

    protected override IReadOnlyList<MenuItem> MenuOf(Visit item) =>
        [
            Menus.Item("Open", null, () => Open(item)),
            Menus.Item("Open in new tab", IconKind.ExternalLink, () => session.OpenTab(activate: false).Go(item.Address)),
            Menus.Item("Copy address", IconKind.Copy, () => session.Host.Copy(item.Address)),
            MenuItem.Separator(),
            Menus.Item("Remove", IconKind.Trash2, () => Remove(item), shortcut: "Delete"),
        ];

    // The time alone for today; else the date before it.
    internal static string When(DateTimeOffset at, TimeProvider clock)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(at, clock.LocalTimeZone);
        string format = local.Date == clock.GetLocalNow().Date ? "HH:mm" : "yyyy-MM-dd HH:mm";
        return local.ToString(format, CultureInfo.InvariantCulture);
    }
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
            HistoryPage.When(item.Ended ?? item.Started, clock)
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

    private static string Left(TimeSpan time) =>
        time.TotalSeconds < 60 ? $"{Math.Max(1, Math.Ceiling(time.TotalSeconds))} s left"
        : time.TotalMinutes < 60 ? $"{Math.Ceiling(time.TotalMinutes)} min left"
        : $"{Math.Floor(time.TotalHours)} h {time.Minutes} min left";

    private async Task OpenAsync(DownloadItem item)
    {
        if (item.State != DownloadState.Finished)
            return;
        if (
            item.IsProgram
            && !await session.Host.ConfirmAsync(
                "Run this file?",
                $"\"{DisplayText.Line(item.Name)}\" from {DisplayText.Host(item.Address)} is a program or can start one. "
                    + "It can change this computer and read your files. Run it only if you trust where it comes from.",
                "Run"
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
