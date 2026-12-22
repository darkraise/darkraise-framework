using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Git.Config;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;

namespace Darkraise.Git.Log;

public enum LogSource
{
    Git,
    Managed,
}

public static class GitHistory
{
    // The first batch matches the app's 500-row append so the first screen arrives quickly; later batches
    // are larger because each one reopens the pack files.
    internal const int FirstBatchSize = 500;
    internal const int BatchSize = 5000;

    // Variables git reads to change which commits are parents of which; the managed reader reads only the default
    // files and ref namespace.
    private static readonly string[] AncestryVariables = ["GIT_SHALLOW_FILE", "GIT_GRAFT_FILE", "GIT_REPLACE_REF_BASE"];

    private static readonly Comparer<byte[]> ByteOrder = Comparer<byte[]>.Create((x, y) => x.AsSpan().SequenceCompareTo(y));

    // Reads config files and object directories: call it off the UI thread.
    public static LogSource Resolve(RepositoryLayout layout, LogQuery query, LogSource preferred)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);

        if (preferred != LogSource.Managed || UnsupportedReason(layout, query) is not null)
            return LogSource.Git;
        // The snapshot read takes git log without a usable commit-graph; core.commitGraph needs configuration, so
        // only the two file checks are made here.
        if (File.Exists(Path.Combine(layout.CommonDir, "shallow")) || !HasCommitGraphFile(layout))
            return LogSource.Git;
        return LogSource.Managed;
    }

    private static bool HasCommitGraphFile(RepositoryLayout layout) =>
        ObjectDirectories
            .Resolve(Path.Combine(layout.CommonDir, "objects"))
            .Any(directory =>
                File.Exists(Path.Combine(directory, "info", "commit-graph"))
                || File.Exists(Path.Combine(directory, "info", "commit-graphs", "commit-graph-chain"))
            );

    // The managed reader when Resolve allows it and the walk succeeds, otherwise git log. If a later batch
    // fails, the stream continues from git log after the commits already produced, so the output is always
    // git's sequence. The overload that takes a RefSnapshot reads from the caller's refs instead of reading them.
    public static async IAsyncEnumerable<CommitInfo> ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        LogSource preferred = LogSource.Managed,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(query);

        ManagedHistory? history = null;
        if (query.Revisions.Count > 0 && preferred == LogSource.Managed)
        {
            try
            {
                // The support checks read files, so even they stay off the caller's thread.
                history = await Task.Run(() => PrepareAsync(runner, layout, query, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (IsFallbackReason(exception))
            {
                history = null;
            }
        }

        var source = history is null
            ? GitLog.ReadAsync(runner, layout, query, cancellationToken)
            : WithFallbackAsync(
                history,
                () => GitLog.ReadAsync(runner, layout, query, cancellationToken),
                null,
                cancellationToken
            );
        await foreach (var commit in source.ConfigureAwait(false))
            yield return commit;
    }

    /// <summary>
    /// Both readers start from GitHistory.StartObjects(refs, query.Revisions); git log receives them on stdin. A
    /// revision the managed reader cannot resolve sends the read to git log with the revisions as arguments.
    /// </summary>
    public static HistoryRead ReadAsync(
        GitRunner runner,
        RepositoryLayout layout,
        RefSnapshot refs,
        LogQuery query,
        HistoryReadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(refs);
        ArgumentNullException.ThrowIfNull(query);

        var resolved = options ?? new HistoryReadOptions();
        return new HistoryRead(read => ReadSnapshotAsync(read, runner, layout, refs, query, resolved, cancellationToken));
    }

    private static async IAsyncEnumerable<CommitInfo> ReadSnapshotAsync(
        HistoryRead read,
        GitRunner runner,
        RepositoryLayout layout,
        RefSnapshot refs,
        LogQuery query,
        HistoryReadOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        List<string>? starts = null;
        if (query.Revisions.All(IsSupportedRevision))
        {
            try
            {
                starts = StartObjects(refs, query.Revisions);
            }
            catch (ManagedHistoryUnavailableException)
            {
                starts = null;
            }
        }

        if (starts is null)
        {
            read.SetReader(LogSource.Git);
            await foreach (var commit in GitLog.ReadAsync(runner, layout, query, cancellationToken).ConfigureAwait(false))
                yield return commit;
            yield break;
        }

        // Only a complete read of the revisions alone, in a repository with a work tree, keeps a state to update from.
        var keepsState = query == new LogQuery(query.Revisions) && !layout.IsBare;
        // Taken before anything reads them, so an edit during the read leaves the state with the old identity and the
        // next update reads in full.
        var files = keepsState ? StateFiles.Of(layout) : default;
        if (starts.Count == 0)
        {
            read.SetReader(options.Preferred);
            if (keepsState)
            {
                // No process starts for an empty read: the settings come from the caller's cache or are not read.
                var settings = options.Config is null
                    ? (null, false, true)
                    : await SettingsAsync(runner, layout, options.Config, cancellationToken).ConfigureAwait(false);
                if (BuildState(layout, refs, query, starts, [], files, settings.File, settings.HasBlob, options) is { } empty)
                    read.SetState(empty);
            }
            yield break;
        }

        ManagedHistory? history = null;
        if (options.Preferred == LogSource.Managed)
        {
            try
            {
                history = await Task.Run(
                        () => PrepareAsync(runner, layout, query, starts, options, cancellationToken),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (IsFallbackReason(exception))
            {
                history = null;
            }
        }

        IAsyncEnumerable<CommitInfo> FromStarts() => GitLog.ReadFromAsync(runner, layout, query, starts, cancellationToken);
        IAsyncEnumerable<CommitInfo> source;
        // The managed reader read the mailmap settings before it walked; a git log read takes them from the cache, or
        // asks git, only once its log process has yielded or ended, so the settings never delay the first rows.
        Task<(string? File, bool HasBlob, bool CommitGraphEnabled)>? settingsRead = null;
        if (history is null)
        {
            read.SetReader(LogSource.Git);
            source = FromStarts();
        }
        else
        {
            read.SetReader(LogSource.Managed);
            read.WalkForTest = history.WalkForTest;
            settingsRead = Task.FromResult((history.MailmapFile, false, true));
            source = WithFallbackAsync(history, FromStarts, () => read.SetReader(LogSource.Git), cancellationToken);
        }

        var commits = keepsState ? new List<CommitInfo>() : null;
        try
        {
            await foreach (var commit in source.ConfigureAwait(false))
            {
                if (commits is not null)
                {
                    commits.Add(commit);
                    settingsRead ??= SettingsAsync(runner, layout, options.Config, cancellationToken);
                }
                yield return commit;
            }
            if (commits is not null)
            {
                settingsRead ??= SettingsAsync(runner, layout, options.Config, cancellationToken);
                var (file, hasBlob, _) = await settingsRead.ConfigureAwait(false);
                if (BuildState(layout, refs, query, starts, commits, files, file, hasBlob, options) is { } state)
                    read.SetState(state);
            }
        }
        finally
        {
            // A read that ended early leaves its settings read unobserved; its failure is of no interest then.
            if (settingsRead is { IsCompleted: false })
                _ = settingsRead.ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
        }
    }

    // Each starting object once, classified by the commits the read yielded, else by the object store; an object the
    // read cannot classify, or a mailmap.blob only git can load, leaves no state.
    private static HistoryState? BuildState(
        RepositoryLayout layout,
        RefSnapshot refs,
        LogQuery query,
        List<string> startObjects,
        List<CommitInfo> commits,
        StateFiles files,
        string? mailmapFile,
        bool hasMailmapBlob,
        HistoryReadOptions options
    )
    {
        if (hasMailmapBlob)
            return null;

        var ids = new List<string>(startObjects.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in startObjects)
        {
            if (seen.Add(id))
                ids.Add(id);
        }
        var commitTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var gitRef in refs.Refs)
            commitTargets.TryAdd(gitRef.Target, gitRef.CommitTarget);

        // Only the candidates are looked for in the yielded commits, so no index of the whole read is built here.
        var candidates = new HashSet<string>(ids, StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (commitTargets.TryGetValue(id, out var target))
                candidates.Add(target);
        }
        var yielded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var commit in commits)
        {
            if (candidates.Contains(commit.Sha))
                yielded.Add(commit.Sha);
        }

        var starts = new HistoryStart[ids.Count];
        ObjectReadSession? session = null;
        try
        {
            for (var i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                if (commitTargets.TryGetValue(id, out var target) && yielded.Contains(target))
                    starts[i] = new HistoryStart(id, target);
                else if (yielded.Contains(id))
                    starts[i] = new HistoryStart(id, id);
                else
                {
                    session ??= OpenClassifyingSession(layout, options);
                    if (session is null || !TryClassify(session, id, out var commit))
                        return null;
                    starts[i] = new HistoryStart(id, commit);
                }
            }
        }
        finally
        {
            session?.Dispose();
        }

        // mailmap.file is named by the settings, which a git log read takes only once its rows flow, so that file's
        // identity is the one taken here.
        var identities = new List<FileIdentity>(4) { files.Mailmap };
        if (!string.IsNullOrEmpty(mailmapFile))
            identities.Add(FileIdentity.Of(Path.Combine(layout.WorkTree ?? layout.GitDir, mailmapFile)));
        identities.Add(files.Shallow);
        identities.Add(files.Grafts);
        var replaceRefs = refs
            .Refs.Where(gitRef => gitRef.Name.StartsWith("refs/replace/", StringComparison.Ordinal))
            .Select(gitRef => (gitRef.Name, gitRef.Target))
            .ToArray();
        return new HistoryState(commits, query, starts, replaceRefs, identities);
    }

    // The files a state records whose names need no settings: .mailmap, the shallow file and info/grafts.
    private readonly record struct StateFiles(FileIdentity Mailmap, FileIdentity Shallow, FileIdentity Grafts)
    {
        public static StateFiles Of(RepositoryLayout layout) =>
            new(
                FileIdentity.Of(Path.Combine(layout.WorkTree ?? layout.GitDir, ".mailmap")),
                FileIdentity.Of(Path.Combine(layout.CommonDir, "shallow")),
                FileIdentity.Of(Path.Combine(layout.CommonDir, "info", "grafts"))
            );
    }

    private static ObjectReadSession? OpenClassifyingSession(RepositoryLayout layout, HistoryReadOptions options)
    {
        try
        {
            if (ObjectStoreSupport.Check(layout) != ObjectStoreUnsupportedReason.None)
                return null;
            return (options.Objects ?? ObjectDatabase.Open(layout)).OpenSession();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    // A commit is itself, a tag is peeled as the walk peels it, a tree or blob resolves to no commit.
    private static bool TryClassify(ObjectReadSession session, string id, out string? commit)
    {
        commit = null;
        var sha = id;
        for (var depth = 0; depth < 1000; depth++)
        {
            if (!session.TryRead(sha, out var obj))
                return false;
            switch (obj.Type)
            {
                case GitObjectType.Commit:
                    commit = sha;
                    return true;
                case GitObjectType.Tag:
                    sha = HistoryWalker.TagTarget(sha, obj.Content.Span);
                    break;
                default:
                    return true;
            }
        }
        return false;
    }

    private static async IAsyncEnumerable<CommitInfo> WithFallbackAsync(
        ManagedHistory history,
        Func<IAsyncEnumerable<CommitInfo>> gitLog,
        Action? fellBack,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var produced = new List<ulong>();
        var failed = false;
        var managed = history.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                try
                {
                    if (!await managed.MoveNextAsync().ConfigureAwait(false))
                        break;
                }
                catch (Exception exception) when (IsFallbackReason(exception))
                {
                    failed = true;
                    break;
                }
                produced.Add(Fingerprint(managed.Current));
                yield return managed.Current;
            }
        }
        finally
        {
            await managed.DisposeAsync().ConfigureAwait(false);
            history.Dispose();
        }

        if (!failed)
            yield break;

        fellBack?.Invoke();
        // git emits the same sequence, so skip what was already produced, checking that each skipped commit
        // is the one produced at that position, identities included: a mailmap edited since the managed
        // reader loaded it would otherwise leave a stream that mixes two snapshots.
        var skipped = 0;
        await foreach (var commit in gitLog().ConfigureAwait(false))
        {
            if (skipped < produced.Count)
            {
                if (Fingerprint(commit) != produced[skipped])
                {
                    throw new InvalidDataException(
                        $"git log has {commit.Sha} at position {skipped}, which differs from the commit the managed reader produced there; the history changed while it was read."
                    );
                }
                skipped++;
                continue;
            }
            yield return commit;
        }

        if (skipped < produced.Count)
        {
            throw new InvalidDataException(
                $"git log returned {skipped} commits where the managed reader had already produced {produced.Count}; the history changed while it was read."
            );
        }
    }

    private const ulong FnvOffsetBasis = 14695981039346656037;
    private const ulong FnvPrime = 1099511628211;

    // An FNV-1a variant over UTF-16 code units of the fields the late-fallback check compares, so it keeps 8
    // bytes per produced commit rather than the commit. Equal commits always give equal fingerprints; unequal
    // ones collide with probability about 2^-64. DateTimeOffset equality compares the instant, so only UtcTicks
    // is hashed, and every string is length-prefixed so field boundaries cannot shift.
    internal static ulong Fingerprint(CommitInfo commit)
    {
        var hash = HashText(FnvOffsetBasis, commit.Sha);
        hash = HashText(hash, commit.Subject);
        hash = HashSignature(hash, commit.Author);
        hash = HashSignature(hash, commit.Committer);
        hash = HashValue(hash, (ulong)commit.Parents.Count);
        foreach (var parent in commit.Parents)
            hash = HashText(hash, parent);
        return hash;
    }

    private static ulong HashSignature(ulong hash, GitSignature signature)
    {
        hash = HashText(hash, signature.Name);
        hash = HashText(hash, signature.Email);
        return HashValue(hash, (ulong)signature.When.UtcTicks);
    }

    private static ulong HashText(ulong hash, string text)
    {
        hash = HashValue(hash, (ulong)text.Length);
        foreach (var c in text)
            hash = (hash ^ c) * FnvPrime;
        return hash;
    }

    private static ulong HashValue(ulong hash, ulong value)
    {
        for (var shift = 0; shift < 64; shift += 8)
            hash = (hash ^ (byte)(value >> shift)) * FnvPrime;
        return hash;
    }

    // The managed path alone, for the cross-check harness: throws where ReadAsync would fall back to git.
    internal static async IAsyncEnumerable<CommitInfo> ReadManagedAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        Action<TopoWalk?>? walkForTest = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        if (query.Revisions.Count == 0)
            yield break;

        var history = await Task.Run(() => PrepareAsync(runner, layout, query, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        walkForTest?.Invoke(history.WalkForTest);
        await foreach (var commit in history.ReadAsync(cancellationToken).ConfigureAwait(false))
            yield return commit;
    }

    internal static string? UnsupportedReason(RepositoryLayout layout, LogQuery query)
    {
        // A query that sets anything beyond Revisions and MaxCount (a filter a later plan adds to LogQuery)
        // is not equal to this rebuilt copy, so it goes to git until the walker implements that filter.
        if (query != new LogQuery(query.Revisions, query.MaxCount))
            return "the query uses filters the managed reader does not implement";
        // GitRunner hands git this process's environment, so what is set here is what git would see.
        foreach (var name in AncestryVariables)
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)))
                return $"{name} is set";
        }
        // git reads HEAD:.mailmap in a bare repository, a blob this reader does not load.
        if (layout.IsBare)
            return "bare repository";
        ObjectStoreUnsupportedReason store;
        try
        {
            store = ObjectStoreSupport.Check(layout);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"object store unreadable: {exception.Message}";
        }
        if (store != ObjectStoreUnsupportedReason.None)
            return $"object store: {store}";
        foreach (var revision in query.Revisions)
        {
            if (!IsSupportedRevision(revision))
                return $"revision '{revision}'";
        }
        return null;
    }

    internal static async Task<ManagedHistory> PrepareAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        CancellationToken cancellationToken
    )
    {
        var reason = UnsupportedReason(layout, query);
        if (reason is not null)
            throw new ManagedHistoryUnavailableException(reason);

        var refs = await RefStore.ReadAsync(runner, layout, cancellationToken).ConfigureAwait(false);
        return await PrepareSupportedAsync(
                runner,
                layout,
                query,
                StartObjects(refs, query.Revisions),
                null,
                false,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // Reads no refs: the walk starts from the given objects.
    internal static Task<ManagedHistory> PrepareAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        IReadOnlyList<string> starts,
        HistoryReadOptions? options,
        CancellationToken cancellationToken
    )
    {
        var reason = UnsupportedReason(layout, query);
        if (reason is not null)
            throw new ManagedHistoryUnavailableException(reason);
        // Without a usable commit-graph the managed reader's full walk is slower than git log, so a managed
        // preference reads through git log unless the caller forces the walk.
        var requireGraph = options?.ForceManagedWalk != true;
        return PrepareSupportedAsync(runner, layout, query, starts, options, requireGraph, cancellationToken);
    }

    private static async Task<ManagedHistory> PrepareSupportedAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        IReadOnlyList<string> starts,
        HistoryReadOptions? options,
        bool requireGraph,
        CancellationToken cancellationToken
    )
    {
        var database = options?.Objects ?? ObjectDatabase.Open(layout);
        // The walk needs core.commitGraph, so the settings are read first.
        var (mailmapFile, hasMailmapBlob, commitGraphEnabled) = await SettingsAsync(
                runner,
                layout,
                options?.Config,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (hasMailmapBlob)
            throw new ManagedHistoryUnavailableException("mailmap.blob is configured");

        // The walk and every batch share one session; the history disposes it when its enumeration ends.
        var session = database.OpenSession();
        try
        {
            var pool = new IdentityPool();
            var (walk, order) = await Task.Run(
                    () => Walk(layout, database, session, starts, commitGraphEnabled, requireGraph, pool, cancellationToken),
                    cancellationToken
                )
                .ConfigureAwait(false);
            int? limit = query.MaxCount is int maxCount && maxCount >= 0 ? maxCount : null;
            var mailmap = Mailmap.Load(layout, mailmapFile);
            if (walk is not null)
                return new ManagedHistory(database, walk, limit, mailmap, session, pool) { MailmapFile = mailmapFile };
            if (limit is int count && order!.Count > count)
                order.RemoveRange(count, order.Count - count);
            return new ManagedHistory(database, order!, mailmap, session, pool) { MailmapFile = mailmapFile };
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Checks, without starting a process or reading configuration, whether the previous state still describes what a
    /// full read would print; a changed setting waits for the next full read. Never modifies previous.
    /// </summary>
    public static Task<HistoryUpdate> UpdateAsync(
        GitRunner runner,
        RepositoryLayout layout,
        HistoryState previous,
        RefSnapshot refs,
        LogQuery query,
        HistoryReadOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(refs);
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        static Task<HistoryUpdate> Full(FullReadReason reason) => Task.FromResult(new HistoryUpdate(null, reason, 0, 0, null));

        if (query != new LogQuery(query.Revisions))
            return Full(FullReadReason.QueryFiltered);
        if (!query.Revisions.SequenceEqual(previous.Query.Revisions, StringComparer.Ordinal))
            return Full(FullReadReason.RevisionsChanged);
        // The files run .mailmap, mailmap.file when one was set, the shallow file, info/grafts.
        for (var i = 0; i < previous.Files.Count; i++)
        {
            var recorded = previous.Files[i];
            if (FileIdentity.Of(recorded.Path) == recorded)
                continue;
            return Full(
                i == previous.Files.Count - 1 ? FullReadReason.GraftsChanged
                : i == previous.Files.Count - 2 ? FullReadReason.ShallowChanged
                : FullReadReason.MailmapChanged
            );
        }
        var replaceRefs = refs
            .Refs.Where(gitRef => gitRef.Name.StartsWith("refs/replace/", StringComparison.Ordinal))
            .Select(gitRef => (gitRef.Name, gitRef.Target));
        if (!replaceRefs.SequenceEqual(previous.ReplaceRefs))
            return Full(FullReadReason.ReplaceRefsChanged);

        List<string> starts;
        try
        {
            starts = StartObjects(refs, query.Revisions).Distinct(StringComparer.Ordinal).ToList();
        }
        catch (ManagedHistoryUnavailableException)
        {
            return Full(FullReadReason.StartObjectUnresolved);
        }
        if (starts.SequenceEqual(previous.Starts.Select(start => start.Id), StringComparer.Ordinal))
            return Task.FromResult(new HistoryUpdate(previous, null, 0, 0, null));
        var resolved = Resolve(previous, refs, starts, out var unseen);
        // The commit-graph rule is for full reads: a delta is small enough to read from the objects alone.
        if (
            unseen is not null
            && ((options?.Preferred ?? LogSource.Managed) != LogSource.Managed || UnsupportedReason(layout, query) is not null)
        )
        {
            return UpdateThroughGitLogAsync(
                runner,
                layout,
                previous,
                refs,
                query,
                starts,
                resolved,
                unseen,
                options,
                cancellationToken
            );
        }
        if (StartMissing(layout, previous, starts, options))
            return Full(FullReadReason.StartObjectMissing);
        try
        {
            return Task.FromResult(UpdateManaged(layout, previous, query, starts, resolved, unseen, options, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<HistoryUpdate>(cancellationToken);
        }
        catch (Exception exception)
        {
            return Task.FromException<HistoryUpdate>(exception);
        }
    }

    // A recorded starting ID keeps its recorded commit; an unseen ID is a commit when the state holds it or the commit
    // its ref peels to. The rest are new tips, listed in unseen by their index and left default in the result.
    private static HistoryStart[] Resolve(HistoryState previous, RefSnapshot refs, List<string> starts, out List<int>? unseen)
    {
        var recorded = new Dictionary<string, string?>(previous.Starts.Count, StringComparer.Ordinal);
        foreach (var start in previous.Starts)
            recorded.TryAdd(start.Id, start.Commit);
        Dictionary<string, string>? peeled = null;
        var resolved = new HistoryStart[starts.Count];
        unseen = null;
        for (var i = 0; i < starts.Count; i++)
        {
            var id = starts[i];
            if (!recorded.TryGetValue(id, out var commit))
            {
                if (previous.IndexOf(id) >= 0)
                    commit = id;
                else
                {
                    peeled ??= PeeledTargets(refs);
                    if (!peeled.TryGetValue(id, out var target) || previous.IndexOf(target) < 0)
                    {
                        (unseen ??= []).Add(i);
                        continue;
                    }
                    commit = target;
                }
            }
            resolved[i] = new HistoryStart(id, commit);
        }
        return resolved;
    }

    // Reads the new tips' commits from the store, then runs the update's steps. Starts no process.
    private static HistoryUpdate UpdateManaged(
        RepositoryLayout layout,
        HistoryState previous,
        LogQuery query,
        List<string> starts,
        HistoryStart[] resolved,
        List<int>? unseen,
        HistoryReadOptions? options,
        CancellationToken cancellationToken
    )
    {
        if (unseen is null)
            return Order(previous, query, resolved, [], _ => -1, null, cancellationToken);
        var mailmapFile = previous.Files.Count == 4 ? previous.Files[1].Path : null;
        var mailmap = previous.Files.Count == 0 ? Mailmap.Parse("") : Mailmap.Load(layout, mailmapFile);
        using var session = (options?.Objects ?? ObjectDatabase.Open(layout)).OpenSession();
        var deltaReader = new DeltaReader(session, previous, ShallowFile.Read(layout), mailmap, new IdentityPool());
        foreach (var i in unseen)
            resolved[i] = new HistoryStart(starts[i], deltaReader.Peel(starts[i], cancellationToken));
        var reader = deltaReader.ObjectsRead > 0 ? LogSource.Managed : (LogSource?)null;
        return Order(previous, query, resolved, deltaReader.Commits, deltaReader.IndexOf, reader, cancellationToken);
    }

    // git log lists what the new tips reach outside the recorded starts' commits, which is everything the state holds;
    // git applies the mailmap itself. A pruned recorded commit fails git, and the store is opened only then, to tell a
    // gone starting object (a full read) from a failure the caller sees; in an unreadable store the failure stands.
    private static async Task<HistoryUpdate> UpdateThroughGitLogAsync(
        GitRunner runner,
        RepositoryLayout layout,
        HistoryState previous,
        RefSnapshot refs,
        LogQuery query,
        List<string> starts,
        HistoryStart[] resolved,
        List<int> unseen,
        HistoryReadOptions? options,
        CancellationToken cancellationToken
    )
    {
        var lines = new List<string>(unseen.Count + previous.Starts.Count);
        foreach (var i in unseen)
            lines.Add(starts[i]);
        foreach (var commit in previous.Starts.Select(start => start.Commit).OfType<string>().Distinct(StringComparer.Ordinal))
            lines.Add("^" + commit);
        var delta = new List<CommitInfo>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            await foreach (
                var commit in GitLog.ReadFromAsync(runner, layout, query, lines, cancellationToken).ConfigureAwait(false)
            )
            {
                if (previous.IndexOf(commit.Sha) < 0 && index.TryAdd(commit.Sha, delta.Count))
                    delta.Add(commit);
            }
        }
        catch (GitCommandException) when (StartMissing(layout, previous, starts, options))
        {
            return new HistoryUpdate(null, FullReadReason.StartObjectMissing, 0, 0, null);
        }

        bool Listed(string sha) => previous.IndexOf(sha) >= 0 || index.ContainsKey(sha);
        Dictionary<string, string>? targets = null;
        foreach (var i in unseen)
        {
            var id = starts[i];
            if (!Listed(id))
            {
                targets ??= PeeledTargets(refs);
                if (!targets.TryGetValue(id, out var target) || !Listed(target))
                    return new HistoryUpdate(null, FullReadReason.StartObjectUnresolved, 0, 0, LogSource.Git);
                id = target;
            }
            resolved[i] = new HistoryStart(starts[i], id);
        }
        return Order(
            previous,
            query,
            resolved,
            delta,
            sha => index.TryGetValue(sha, out var position) ? position : -1,
            LogSource.Git,
            cancellationToken
        );
    }

    // Keeps the commits the starting objects reach in the state and the delta, checks that every kept commit's parents
    // are kept, and orders the kept commits as the full walk would.
    private static HistoryUpdate Order(
        HistoryState previous,
        LogQuery query,
        HistoryStart[] resolved,
        List<CommitInfo> delta,
        Func<string, int> deltaIndex,
        LogSource? reader,
        CancellationToken cancellationToken
    )
    {
        var commits = previous.Commits;
        var total = commits.Count + delta.Count;
        int Position(string sha)
        {
            var position = previous.IndexOf(sha);
            if (position >= 0)
                return position;
            position = deltaIndex(sha);
            return position < 0 ? -1 : commits.Count + position;
        }
        CommitInfo At(int position) => position < commits.Count ? commits[position] : delta[position - commits.Count];

        var starts = new List<int>(resolved.Length);
        foreach (var start in resolved)
        {
            if (start.Commit is null)
                continue;
            var position = Position(start.Commit);
            if (position < 0)
                return new HistoryUpdate(null, FullReadReason.NotClosed, 0, 0, null);
            starts.Add(position);
        }
        var order = HistoryWalker.TopologicalOrder(
            starts,
            total,
            position => At(position).Parents,
            Position,
            position => (ulong)Math.Max(0L, At(position).Committer.When.ToUnixTimeSeconds()),
            cancellationToken
        );
        if (order is null)
            return new HistoryUpdate(null, FullReadReason.NotClosed, 0, 0, null);
        var ordered = new CommitInfo[order.Length];
        var keptHeld = 0;
        for (var i = 0; i < order.Length; i++)
        {
            ordered[i] = At(order[i]);
            if (order[i] < commits.Count)
                keptHeld++;
        }
        var state = new HistoryState(ordered, query, resolved, previous.ReplaceRefs, previous.Files);
        return new HistoryUpdate(state, null, delta.Count, commits.Count - keptHeld, reader);
    }

    // A ref's object ID to the commit it peels to, for refs the snapshot carries a peeled target for.
    private static Dictionary<string, string> PeeledTargets(RefSnapshot refs)
    {
        var peeled = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var gitRef in refs.Refs)
        {
            if (gitRef.PeeledTarget is not null)
                peeled.TryAdd(gitRef.Target, gitRef.PeeledTarget);
        }
        return peeled;
    }

    // A recorded starting object the new snapshot no longer names, looked up where the store can be read; a session
    // opens only when there is one, and closes before the check returns.
    private static bool StartMissing(
        RepositoryLayout layout,
        HistoryState previous,
        List<string> starts,
        HistoryReadOptions? options
    )
    {
        var current = new HashSet<string>(starts, StringComparer.Ordinal);
        var gone = previous.Starts.Where(start => !current.Contains(start.Id)).Select(start => start.Id).ToList();
        if (gone.Count == 0)
            return false;
        try
        {
            if (ObjectStoreSupport.Check(layout) != ObjectStoreUnsupportedReason.None)
                return false;
            using var session = (options?.Objects ?? ObjectDatabase.Open(layout)).OpenSession();
            return gone.Any(id => !session.TryRead(id, out _));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    internal static List<string> StartObjects(RefSnapshot refs, IReadOnlyList<string> revisions)
    {
        var starts = new List<string>();
        foreach (var revision in revisions)
        {
            switch (revision)
            {
                case "--branches":
                    AddRefs(refs, "refs/heads/", starts);
                    break;
                case "--remotes":
                    AddRefs(refs, "refs/remotes/", starts);
                    break;
                case "--tags":
                    AddRefs(refs, "refs/tags/", starts);
                    break;
                case "HEAD":
                    starts.Add(refs.Head.Sha ?? throw new ManagedHistoryUnavailableException("HEAD is unborn"));
                    break;
                default:
                    if (IsObjectId(revision))
                    {
                        starts.Add(revision.ToLowerInvariant());
                        break;
                    }
                    var match =
                        refs.Refs.FirstOrDefault(r => r.Name == revision)
                        ?? throw new ManagedHistoryUnavailableException($"ref '{revision}' does not exist");
                    starts.Add(match.Target);
                    break;
            }
        }
        return starts;
    }

    // HEAD, a valid full ref name, a full object id, and the ref-set options LogQuery.AllRefs uses. Short
    // names need git's ref and root-ref resolution rules, so they go to git.
    internal static bool IsSupportedRevision(string revision)
    {
        if (revision is "--branches" or "--remotes" or "--tags" or "HEAD" || IsObjectId(revision))
            return true;
        return revision.StartsWith("refs/", StringComparison.Ordinal) && IsValidRefName(revision);
    }

    // git's check_refname_format: no empty component, no component starting with '.' or ending in ".lock",
    // no "..", "@{", control character, space, ~ ^ : ? * [ \ or DEL, and no '.' at the end.
    internal static bool IsValidRefName(string name)
    {
        if (name.Length == 0 || name == "@" || name.EndsWith('.'))
            return false;
        if (name.Contains("..", StringComparison.Ordinal) || name.Contains("@{", StringComparison.Ordinal))
            return false;
        // Allocation-free: a history read checks every ref before git starts.
        foreach (var c in name)
        {
            if (c < ' ' || c is ' ' or '~' or '^' or ':' or '?' or '*' or '[' or '\\' or '\u007f')
                return false;
        }
        var rest = name.AsSpan();
        while (true)
        {
            var end = rest.IndexOf('/');
            var component = end < 0 ? rest : rest[..end];
            if (component.Length == 0 || component[0] == '.' || component.EndsWith(".lock", StringComparison.Ordinal))
                return false;
            if (end < 0)
                return true;
            rest = rest[(end + 1)..];
        }
    }

    private static bool IsFallbackReason(Exception exception) =>
        exception
            is ManagedHistoryUnavailableException
                or InvalidDataException
                or NotSupportedException
                or IOException
                or UnauthorizedAccessException
                or GitCommandException;

    private static bool IsObjectId(string value) => value.Length == ObjectId.HexLength && value.All(char.IsAsciiHexDigit);

    private static void AddRefs(RefSnapshot refs, string prefix, List<string> starts)
    {
        // git lists refs in the byte order of their names and skips a ref whose name is invalid. RefStore's snapshot is
        // in ordinal order, which is that byte order for names below U+D800, so the names are sorted by their UTF-8
        // bytes only when a name holds a surrogate or a character from U+E000 up, or the snapshot is out of order.
        var selected = new List<GitRef>();
        var inByteOrder = true;
        foreach (var r in refs.Refs)
        {
            if (!r.Name.StartsWith(prefix, StringComparison.Ordinal) || !IsValidRefName(r.Name))
                continue;
            if (
                inByteOrder
                && (
                    (selected.Count > 0 && string.CompareOrdinal(selected[^1].Name, r.Name) > 0)
                    || r.Name.AsSpan().IndexOfAnyInRange('\uD800', '\uFFFF') >= 0
                )
            )
                inByteOrder = false;
            selected.Add(r);
        }
        if (!inByteOrder)
        {
            selected = selected
                .Select(r => (Key: Encoding.UTF8.GetBytes(r.Name), Ref: r))
                .OrderBy(r => r.Key, ByteOrder)
                .Select(r => r.Ref)
                .ToList();
        }
        foreach (var r in selected)
            starts.Add(r.Target);
    }

    // The incremental walk when the graph allows it, otherwise the full walk's list.
    private static (TopoWalk? Walk, List<HistoryNode>? Order) Walk(
        RepositoryLayout layout,
        ObjectDatabase database,
        ObjectReadSession session,
        IReadOnlyList<string> starts,
        bool commitGraphEnabled,
        bool requireGraph,
        IdentityPool pool,
        CancellationToken cancellationToken
    )
    {
        // git ignores the commit-graph in a shallow repository: the graph would still hold the cut parents.
        var shallow = ShallowFile.Read(layout);
        var graph = shallow is null && commitGraphEnabled ? database.ReadCommitGraph() : null;
        if (requireGraph && graph is null)
        {
            throw new ManagedHistoryUnavailableException(
                shallow is not null ? "shallow repository"
                : !commitGraphEnabled ? "core.commitGraph is false"
                : "no commit-graph"
            );
        }
        if (graph is not null && TopoWalk.TryStart(session, graph, starts, cancellationToken) is { } walk)
            return (walk, null);
        return (null, HistoryWalker.Walk(session, graph, shallow, starts, cancellationToken, pool));
    }

    // A caller's config snapshot answers without a process, except for a mailmap.file only git can expand.
    private static async Task<(string? File, bool HasBlob, bool CommitGraphEnabled)> SettingsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        GitConfigCache? config,
        CancellationToken cancellationToken
    )
    {
        if (config is not null)
        {
            var snapshot = await config.GetAsync(cancellationToken).ConfigureAwait(false);
            var file = snapshot.Get("mailmap.file");
            if (file is null || TryExpandPath(runner, file, out file))
            {
                return (
                    file,
                    snapshot.GetAll("mailmap.blob").Any(value => value.Length > 0),
                    ObjectStoreSupport.IsTrue(snapshot.Get("core.commitgraph"))
                );
            }
        }
        return await ReadSettingsAsync(runner, layout, cancellationToken).ConfigureAwait(false);
    }

    // git config --type=path's expansion for the cases that need no account lookup or install prefix: "~/" is
    // the home git sees, and a value without a leading "~" or "%(prefix)" is kept.
    private static bool TryExpandPath(GitRunner runner, string value, out string path)
    {
        path = value;
        if (value.StartsWith("~/", StringComparison.Ordinal))
        {
            var home =
                runner.Options.Isolation?.HomeDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            path = home + value[1..];
            return true;
        }
        return !value.StartsWith('~') && !value.StartsWith("%(prefix)", StringComparison.Ordinal);
    }

    // git log applies mailmap.file, mailmap.blob and core.commitGraph from every config layer, so ask git for
    // them.
    private static async Task<(string? File, bool HasBlob, bool CommitGraphEnabled)> ReadSettingsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        CancellationToken cancellationToken
    )
    {
        var result = await runner
            .RunAsync(
                new GitInvocation(
                    layout.CommandDirectory,
                    ["config", "-z", "--type=path", "--get-regexp", @"^(mailmap\.(file|blob)|core\.commitgraph)$"]
                ),
                cancellationToken
            )
            .ConfigureAwait(false);
        if (result.ExitCode == 1)
            return (null, false, true);
        if (!result.Success)
            throw new GitCommandException(result);

        string? file = null;
        var hasBlob = false;
        var commitGraphEnabled = true;
        foreach (var record in result.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = record.IndexOf('\n');
            var key = newline < 0 ? record : record[..newline];
            var value = newline < 0 ? string.Empty : record[(newline + 1)..];
            if (key == "mailmap.file")
                file = value;
            else if (key == "mailmap.blob" && value.Length > 0)
                hasBlob = true;
            else if (key == "core.commitgraph")
                commitGraphEnabled = ObjectStoreSupport.IsTrue(value);
        }
        return (file, hasBlob, commitGraphEnabled);
    }
}

internal sealed class ManagedHistory : IDisposable
{
    private readonly ObjectDatabase _database;
    private readonly Mailmap _mailmap;
    private readonly IdentityPool _pool;
    private readonly TopoWalk? _walk;
    private readonly int? _limit;
    private List<HistoryNode>? _order;
    private int _taken;
    private ObjectReadSession? _session;

    /// <summary>Holds an order already walked.</summary>
    public ManagedHistory(
        ObjectDatabase database,
        IReadOnlyList<HistoryNode> order,
        Mailmap mailmap,
        ObjectReadSession? session = null,
        IdentityPool? pool = null
    )
    {
        _database = database;
        _order = order as List<HistoryNode> ?? [.. order];
        _mailmap = mailmap;
        _session = session;
        _pool = pool ?? new IdentityPool();
    }

    /// <summary>
    /// Reads its nodes from the incremental walk, at most limit of them, as the batches ask for them.
    /// </summary>
    public ManagedHistory(
        ObjectDatabase database,
        TopoWalk walk,
        int? limit,
        Mailmap mailmap,
        ObjectReadSession session,
        IdentityPool pool
    )
    {
        _database = database;
        _walk = walk;
        _limit = limit;
        _mailmap = mailmap;
        _session = session;
        _pool = pool;
    }

    /// <summary>The number of commits in the whole order.</summary>
    public int Count => Order.Count;

    /// <summary>The object store the history reads its commits from.</summary>
    public ObjectDatabase Database => _database;

    /// <summary>
    /// The whole order; on a walk it drains the walk first, so a read that wants rows early never asks for it.
    /// </summary>
    public IReadOnlyList<HistoryNode> Order
    {
        get
        {
            if (_order is null)
            {
                _order = [];
                while (TryTake(out var node))
                    _order.Add(node);
            }
            return _order;
        }
    }

    /// <summary>The mailmap the commits' names and emails are mapped with.</summary>
    public Mailmap Mailmap => _mailmap;

    // The mailmap.file setting the history was prepared with, as Mailmap.Load took it.
    internal string? MailmapFile { get; init; }

    internal TopoWalk? WalkForTest => _walk;

    // One session serves every batch, one at a time, and is disposed when the enumeration ends, fails or is
    // cancelled, so pack handles are held for the read and not after it.
    public async IAsyncEnumerable<CommitInfo> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            var position = 0;
            var size = GitHistory.FirstBatchSize;
            while (true)
            {
                var start = position;
                var batch = await Task.Run(() => ReadBatch(start, size, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
                foreach (var commit in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return commit;
                }
                if (batch.Length < size)
                    break;
                position += batch.Length;
                size = GitHistory.BatchSize;
            }
        }
        finally
        {
            Dispose();
        }
    }

    /// <summary>Closes the object read session the history holds.</summary>
    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
    }

    private bool TryTake([NotNullWhen(true)] out HistoryNode? node)
    {
        node = null;
        if (_walk is null || (_limit is int limit && _taken >= limit) || !_walk.TryNext(out node))
            return false;
        _taken++;
        return true;
    }

    private List<HistoryNode> Nodes(int start, int size, CancellationToken cancellationToken)
    {
        if (_order is not null)
            return _order.GetRange(start, Math.Clamp(_order.Count - start, 0, size));
        var nodes = new List<HistoryNode>(size);
        while (nodes.Count < size && TryTake(out var node))
        {
            if ((nodes.Count & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            nodes.Add(node);
        }
        return nodes;
    }

    private CommitInfo[] ReadBatch(int start, int size, CancellationToken cancellationToken)
    {
        var order = Nodes(start, size, cancellationToken);
        var count = order.Count;
        if (count == 0)
            return [];
        var session = _session ??= _database.OpenSession();
        var unread = new List<string>();
        for (var i = 0; i < count; i++)
        {
            if (order[i].Info is null)
                unread.Add(order[i].Sha);
        }
        // Read in pack order rather than walk order, so neighbouring entries come from one read.
        GitObject?[] objects = unread.Count == 0 ? [] : session.TryReadMany(unread);
        var next = 0;
        var batch = new CommitInfo[count];
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = order[i];
            var info = node.Info ?? ToInfo(node, objects[next++], _pool);
            var author = Pooled(_mailmap.Apply(info.Author), info.Author, null);
            var committer = Pooled(_mailmap.Apply(info.Committer), info.Committer, author);
            // Apply returns the signature itself when no entry matches, the common case; then no copy is needed.
            batch[i] =
                ReferenceEquals(author, info.Author) && ReferenceEquals(committer, info.Committer)
                    ? info
                    : info with
                    {
                        Author = author,
                        Committer = committer,
                    };
        }
        return batch;
    }

    // A mailmap replacement goes through the pool too, so a mapped name is shared; a committer mapped to what the
    // author was mapped to is the author.
    private GitSignature Pooled(GitSignature mapped, GitSignature original, GitSignature? author) =>
        ReferenceEquals(mapped, original) ? original : _pool.Signature(mapped.Name, mapped.Email, mapped.When, author);

    internal static CommitInfo ReadInfo(ObjectReadSession session, HistoryNode node) =>
        ToInfo(node, session.TryRead(node.Sha, out var obj) ? obj : null, null);

    private static CommitInfo ToInfo(HistoryNode node, GitObject? obj, IdentityPool? pool)
    {
        if (obj is null || obj.Type != GitObjectType.Commit)
            throw new InvalidDataException($"Commit {node.Sha} from the commit-graph is not in the object store.");
        var content = obj.Content.Span;
        var parsed = CommitObjectParser.Parse(node.Sha, content, CommitObjectParser.ParseHeader(node.Sha, content), pool);
        return new CommitInfo(
            node.Sha,
            node.Parents,
            parsed.Author,
            parsed.Committer,
            CommitObjectParser.ExtractSubject(parsed.Message, pool),
            CommitObjectParser.HasBody(parsed.Message)
        );
    }
}
