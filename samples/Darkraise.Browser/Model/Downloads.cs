using Darkraise.Web.Networking;

namespace Darkraise.Browser.Model;

/// <summary>Tells the system that a file came from the web, so that it warns before it runs it. Called on a thread of the pool.</summary>
public interface IWebMark
{
    /// <summary>Marks a file, before it gets its name. A disk that keeps no marks is no failure.</summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="address">The address it came from, without a user name, a password, a query and a fragment.</param>
    void Put(string path, string address);
}

/// <summary>
/// The downloads, the newest first, in <c>downloads.json</c>; at most <see cref="MaxItems"/> that have ended. A file is written on
/// threads of the pool to <c>name.part</c> beside its place, which this browser made and no other file had, gets the mark of the web and
/// then its name, and never replaces a file: one that has the name leads to <c>name (1)</c>. What the list shows changes on the
/// window's thread, through the function given for that. Nothing is ever opened here.
/// </summary>
public sealed class Downloads : ProfileStore
{
    /// <summary>The most ended downloads that are kept in the list.</summary>
    public const int MaxItems = 200;

    private const string BrowserEnded = "The browser was closed before the file was there.";

    // How often the list hears of a download that goes on, and over which time its speed is taken.
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SpeedTime = TimeSpan.FromSeconds(5);

    private readonly ProfileFile<IReadOnlyList<DownloadEntry>> _file;
    private readonly Dictionary<DownloadItem, Run> _runs = [];
    private readonly IWebMark _mark;
    private readonly Action<Action> _post;

    /// <summary>Reads the list. One that ran when the browser ended has failed, and its <c>.part</c> file is deleted.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="writer">What writes the list.</param>
    /// <param name="clock">The time.</param>
    /// <param name="mark">What marks the files.</param>
    /// <param name="post">Runs something on the window's thread later.</param>
    public Downloads(IProfileFolder folder, ProfileWriter writer, TimeProvider clock, IWebMark mark, Action<Action> post)
        : base("downloads.json", folder, writer, clock)
    {
        ArgumentNullException.ThrowIfNull(mark);
        ArgumentNullException.ThrowIfNull(post);
        (_mark, _post) = (mark, post);
        _file = new(
            FileName,
            folder,
            writer,
            [],
            bytes =>
                ProfileJson.Read(bytes, ProfileJson.Files.ListDownloadEntry) is { } entries
                    ? [.. entries.Where(entry => entry is { Id.Length: > 0, Address: not null, Path.Length: > 0 }).Take(MaxItems)]
                    : null,
            entries => ProfileJson.Write([.. entries], ProfileJson.Files.ListDownloadEntry)
        );
        Items = [.. _file.Read().Select(Revive).OfType<DownloadItem>()];
    }

    private sealed class Run(NetworkResponse answer, FileStream file, string part)
    {
        private int _isDecided;

        public NetworkResponse Answer { get; } = answer;

        public FileStream File { get; } = file;

        public string Part { get; } = part;

        public CancellationTokenSource Stop { get; } = new();

        public Queue<(long At, long Bytes)> Samples { get; } = new();

        public ITimer? Timer { get; set; }

        public Task Ended { get; set; } = Task.CompletedTask;

        public long Received;

        // How it ended, on a thread of the pool: the path of the file, or why there is none.
        public string? Path { get; set; }

        public string Reason { get; set; } = "";

        // Whether a beat waits for the window's thread.
        public int IsPosted;

        // Whether the file is given its name or the user stopped it: the first of the two alone happens.
        public bool TryDecide() => Interlocked.Exchange(ref _isDecided, 1) == 0;
    }

    /// <summary>
    /// Raised when a download went on or ended, at most ten times a second for one. <see cref="ProfileStore.Changed"/> is raised when
    /// one came or went.
    /// </summary>
    public event EventHandler<DownloadChangedEventArgs>? ItemChanged;

    /// <summary>Gets the downloads, the newest first.</summary>
    public IReadOnlyList<DownloadItem> Items { get; private set; } = [];

    /// <summary>Gets how many run.</summary>
    public int RunningCount => Items.Count(item => item.State == DownloadState.Running);

    /// <summary>Saves what a server answers. The answer is the list's from here on, which disposes it.</summary>
    /// <param name="answer">The open answer (<c>WebDownloadRequestedEventArgs.Answer</c>).</param>
    /// <param name="folder">The full path of the folder, which is made when it is not there.</param>
    /// <param name="name">
    /// The name: <c>WebDownloadRequestedEventArgs.SuggestedName</c>, or what the user chose. A folder in it is left out.
    /// </param>
    /// <returns>The download, which runs, or has failed already when the folder takes no file.</returns>
    public DownloadItem Start(NetworkResponse answer, string folder, string name)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(name);
        name = FileNames.Safe(name);
        var item = new DownloadItem
        {
            Address = ShownAddress(answer.Address),
            Path = Path.Combine(folder, name),
            Started = Clock.GetUtcNow(),
            BytesExpected = answer.Length,
        };
        Run? run = null;
        if (answer.Failure != NetworkFailure.None)
            Fail(item, DisplayText.Line(answer.Reason ?? ""));
        else if (answer.Status >= 400)
            Fail(item, $"The server gave no file (status {answer.Status}).");
        else
            try
            {
                run = Open(answer, folder, name);
                item.Path = run.Part[..^FileNames.PartSuffix.Length];
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Fail(item, ReasonOf(e));
            }
        Items = [item, .. Items];
        DropOldest();
        if (run is null)
            answer.Dispose();
        else
        {
            _runs[item] = run;
            run.Timer = Clock.CreateTimer(_ => PostBeat(item, run), null, Beat, Beat);
            run.Ended = Task.Run(() => ReceiveAsync(item, run));
        }
        Keep(item);
        RaiseChanged();
        return item;
    }

    /// <summary>Stops a download and deletes what is there of it.</summary>
    /// <param name="item">The download; one that has ended is left as it is.</param>
    public void Cancel(DownloadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (Stop(item, DownloadState.Cancelled, reason: null))
            RaiseItemChanged(item);
    }

    /// <summary>Takes a download that has ended off the list. Its file stays.</summary>
    /// <param name="item">The download; one that runs is left.</param>
    public void Remove(DownloadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        RemoveAll(other => other == item);
    }

    /// <summary>Takes all downloads that have ended off the list. Their files stay.</summary>
    public void RemoveEnded() => RemoveAll(_ => true);

    /// <summary>
    /// Stops what runs, at the end of the browser; the window has asked the user before when <see cref="RunningCount"/> is not 0.
    /// The list is saved after this, by <see cref="ProfileWriter.FlushAsync"/>.
    /// </summary>
    /// <returns>A task that ends when no file is written to any more.</returns>
    public async Task StopAsync()
    {
        KeyValuePair<DownloadItem, Run>[] runs = [.. _runs];
        foreach (DownloadItem item in _runs.Keys.ToArray())
            if (Stop(item, DownloadState.Failed, BrowserEnded))
                RaiseItemChanged(item);
        await Task.WhenAll(runs.Select(run => run.Value.Ended)).ConfigureAwait(true);
        // One that was as good as whole has ended by itself, and the window may not run what was posted any more.
        foreach ((DownloadItem item, Run run) in runs)
            End(item, run);
    }

    /// <summary>Gets one sentence for the user that says why a file was not saved.</summary>
    internal static string ReasonOf(Exception error)
    {
        // ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL and ENOSPC.
        if (error is IOException && (error.HResult & 0xFFFF) is 39 or 112 or 28)
            return "The disk is full.";
        return error switch
        {
            NetworkBodyException body => DisplayText.Line(body.Message),
            UnauthorizedAccessException => "The browser may not write to this folder.",
            PathTooLongException => "The path of the folder is too long.",
            DirectoryNotFoundException => "The folder is not there.",
            _ => "The file could not be written.",
        };
    }

    private static string ShownAddress(string address) =>
        address.Length <= VisitHistory.MaxAddress && KeptText.WebAddress(address) is { } kept ? kept
        : WebOrigin.Of(address) is { IsOpaque: false } origin ? origin + "/"
        // The bytes of a data: address are the file.
        : "about:internet";

    // What the system asks a service about, and shows when it warns.
    private static string MarkedAddress(string address)
    {
        int end = address.AsSpan().IndexOfAny('?', '#');
        return end < 0 ? address : address[..end];
    }

    private static Run Open(NetworkResponse answer, string folder, string name)
    {
        Directory.CreateDirectory(folder);
        foreach (string free in FileNames.Free(name))
        {
            string path = Path.Combine(folder, free);
            string part = path + FileNames.PartSuffix;
            if (Path.Exists(path) || Path.Exists(part))
                continue;
            try
            {
                return new Run(answer, new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1), part);
            }
            catch (IOException) when (Path.Exists(part)) { }
        }
        throw new IOException("Every name is taken.");
    }

    private async Task ReceiveAsync(DownloadItem item, Run run)
    {
        string? reason = null;
        string? path = null;
        try
        {
            await using (run.File.ConfigureAwait(false))
            using (run.Answer)
            {
                byte[] buffer = new byte[128 * 1024];
                while (await run.Answer.Body.ReadAsync(buffer, run.Stop.Token).ConfigureAwait(false) is > 0 and var count)
                {
                    await run.File.WriteAsync(buffer.AsMemory(0, count), run.Stop.Token).ConfigureAwait(false);
                    Interlocked.Add(ref run.Received, count);
                }
                if (run.Answer.Length is { } length && length != run.Received)
                    reason = "The connection ended before the whole file was there.";
            }
            if (reason is null)
            {
                _mark.Put(run.Part, MarkedAddress(item.Address));
                if (run.TryDecide())
                    path = GiveName(run.Part, item.Path);
            }
        }
        catch (Exception e)
        {
            reason = ReasonOf(e);
        }
        if (path is null)
            Discard(run.Part);
        (run.Path, run.Reason) = (path, reason ?? "");
        _post(() => End(item, run));
    }

    private static string GiveName(string part, string path)
    {
        string folder = Path.GetDirectoryName(path)!;
        foreach (string free in FileNames.Free(Path.GetFileName(path)))
        {
            string target = Path.Combine(folder, free);
            for (int tries = 0; !Path.Exists(target); tries++)
                try
                {
                    File.Move(part, target, overwrite: false);
                    return target;
                }
                // A virus scanner looks at a file that is new.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && tries < 20 && File.Exists(part))
                {
                    Thread.Sleep(50);
                }
        }
        throw new IOException("Every name is taken.");
    }

    private void End(DownloadItem item, Run run)
    {
        // The user or the end of the browser stopped it before.
        if (!_runs.Remove(item))
            return;
        run.Timer?.Dispose();
        item.BytesReceived = Interlocked.Read(ref run.Received);
        if (run.Path is { } path)
        {
            (item.Path, item.State, item.Ended) = (path, DownloadState.Finished, Clock.GetUtcNow());
            item.BytesExpected = item.BytesReceived;
            item.BytesPerSecond = 0;
        }
        else
            Fail(item, run.Reason);
        Keep(item);
        RaiseItemChanged(item);
    }

    private bool Stop(DownloadItem item, DownloadState state, string? reason)
    {
        if (!_runs.TryGetValue(item, out Run? run) || !run.TryDecide())
            return false;
        _runs.Remove(item);
        run.Timer?.Dispose();
        run.Stop.Cancel();
        // A server that sends nothing more may hold a read that does not look at the token.
        _ = Task.Run(run.Answer.Dispose);
        item.BytesReceived = Interlocked.Read(ref run.Received);
        (item.State, item.Ended, item.Reason, item.BytesPerSecond) = (state, Clock.GetUtcNow(), reason, 0);
        Keep(item);
        return true;
    }

    private void PostBeat(DownloadItem item, Run run)
    {
        if (Interlocked.Exchange(ref run.IsPosted, 1) != 0)
            return;
        _post(() =>
        {
            Interlocked.Exchange(ref run.IsPosted, 0);
            if (!_runs.ContainsKey(item))
                return;
            (long received, double speed) = (item.BytesReceived, item.BytesPerSecond);
            long now = Clock.GetTimestamp();
            item.BytesReceived = Interlocked.Read(ref run.Received);
            run.Samples.Enqueue((now, item.BytesReceived));
            while (run.Samples.Count > 2 && Clock.GetElapsedTime(run.Samples.Peek().At, now) > SpeedTime)
                run.Samples.Dequeue();
            (long at, long bytes) = run.Samples.Peek();
            double seconds = Clock.GetElapsedTime(at, now).TotalSeconds;
            item.BytesPerSecond = seconds > 0 ? (item.BytesReceived - bytes) / seconds : 0;
            if ((received, speed) != (item.BytesReceived, item.BytesPerSecond))
                RaiseItemChanged(item);
        });
    }

    private void Fail(DownloadItem item, string reason) =>
        (item.State, item.Ended, item.Reason, item.BytesPerSecond) = (
            DownloadState.Failed,
            Clock.GetUtcNow(),
            reason.Length > 0 ? reason : "The file could not be loaded.",
            0
        );

    private void DropOldest()
    {
        DownloadItem[] old = [.. Items.Where(item => item.State != DownloadState.Running).Skip(MaxItems)];
        if (old.Length > 0)
            Items = [.. Items.Except(old)];
    }

    private void RemoveAll(Func<DownloadItem, bool> isGone)
    {
        HashSet<string> gone =
        [
            .. Items.Where(item => item.State != DownloadState.Running && isGone(item)).Select(item => item.Id),
        ];
        if (gone.Count == 0)
            return;
        Items = [.. Items.Where(item => !gone.Contains(item.Id))];
        _file.Change(entries => [.. entries.Where(entry => !gone.Contains(entry.Id))]);
        RaiseChanged();
    }

    // Writes one download into the list on the disk, which may have those of another browser.
    private void Keep(DownloadItem item)
    {
        var kept = new DownloadEntry(
            item.Id,
            item.Address,
            item.Path,
            item.Started,
            item.Ended,
            item.State.ToString(),
            item.Reason,
            item.BytesReceived,
            item.BytesExpected
        );
        _file.Change(entries =>
        {
            List<DownloadEntry> all = [.. entries];
            int index = all.FindIndex(entry => entry.Id == kept.Id);
            if (index >= 0)
                all[index] = kept;
            else
                all.Insert(0, kept);
            return [.. all.Take(MaxItems)];
        });
    }

    private DownloadItem? Revive(DownloadEntry entry)
    {
        if (!Enum.TryParse(entry.State, out DownloadState state) || !Enum.IsDefined(state))
            state = DownloadState.Failed;
        bool brokeOff = state == DownloadState.Running;
        // Another browser writes to it now, and has it in its list.
        if (brokeOff && IsWritten(entry.Path + FileNames.PartSuffix))
            return null;
        var item = new DownloadItem
        {
            Id = entry.Id,
            Address = ShownAddress(entry.Address),
            Path = entry.Path,
            Started = entry.Started,
            BytesExpected = entry.Expected,
            BytesReceived = Math.Max(0, entry.Received),
            State = brokeOff ? DownloadState.Failed : state,
            Ended = brokeOff ? entry.Started : entry.Ended,
            Reason =
                brokeOff ? BrowserEnded
                : entry.Reason is { } reason ? DisplayText.Line(reason)
                : null,
        };
        if (brokeOff)
        {
            Discard(entry.Path + FileNames.PartSuffix);
            Keep(item);
        }
        return item;
    }

    private static bool IsWritten(string part)
    {
        try
        {
            using var file = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return File.Exists(part);
        }
    }

    private static void Discard(string part)
    {
        try
        {
            File.Delete(part);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { }
    }

    private void RaiseItemChanged(DownloadItem item) => ItemChanged?.Invoke(this, new DownloadChangedEventArgs(item));
}

/// <summary>Which download changed.</summary>
/// <param name="item">The download.</param>
public sealed class DownloadChangedEventArgs(DownloadItem item) : EventArgs
{
    /// <summary>Gets the download.</summary>
    public DownloadItem Item { get; } = item;
}
