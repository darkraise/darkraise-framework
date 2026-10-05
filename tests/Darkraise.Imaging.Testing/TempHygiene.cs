using System.Text.RegularExpressions;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// Deletes darkfoto's own stale leftovers from <c>%TEMP%</c>: the backstop for every temp directory this
/// repo creates and then fails to remove. Each site cleans up after itself on the path where its process
/// lives long enough to do so; none of that survives a watchdog force-kill, a crash, or a failing assert
/// outside a <c>finally</c>. Only a sweep on the NEXT run can close that gap, because only the next run is
/// guaranteed to be alive.
///
/// <para>
/// <b>Why it is bounded the way it is.</b> This deletes recursively, the destructive-file-operation class
/// this project guards against everywhere else. <c>Darkfoto.Engine.Tests.Diagnostics.TempHygieneTests</c>
/// holds each of these limits to account.
/// <list type="bullet">
/// <item>A name is ours only when it carries one of darkfoto's prefixes AND ends in a token a machine
/// generated: <see cref="Path.GetRandomFileName"/>'s 8.3 form, a GUID, an engine session id, or a
/// timestamp. A directory a person made by hand and named after the project — <c>darkfoto-exports</c>,
/// <c>df-dcp-samples</c> — is not ours to destroy however old it is; the prefix alone proved nothing. A
/// new producer that generates its tail some other way must extend <c>OwnedName</c> and the tests, or its
/// leftovers are never collected. What the rule cannot tell apart is a hand-typed name that happens to
/// have the 8.3 shape (<c>darkfoto-settings.bak</c> does); the prefix, the age bar and the root guard are
/// what stand between that and a delete.</item>
/// <item>Only direct children of the temp root are considered; it is never walked.</item>
/// <item>Inside the five fixed containers in <c>Containers</c> a child is deleted by age alone, with no
/// <c>OwnedName</c> match: those parents are darkfoto's own per-run folders, named here and created by
/// nothing else, so the container's name stands in for the child's — a wider licence than the top
/// level has.</item>
/// <item>Nothing younger than <see cref="DefaultMinimumAge"/> is touched, so a concurrently running
/// process never has its live directory pulled out from under it. The GuiVerify harness's diagnostic
/// evidence — its run transcript and failure captures — gets <see cref="EvidenceMinimumAge"/> instead, so
/// a failure's only record outlives the weekend nobody read it on.</item>
/// <item>The path in <c>DARKFOTO_RECOVERY_ROOT</c>, anything containing it and anything under it are
/// never touched: that variable is how a developer preserves a recovery store for investigation, and the
/// guard <c>RecoveryRootInitializer.TryDeleteRedirectedRoot</c> applies to that store applies here.</item>
/// <item><see cref="SweepInBackground"/> refuses to run over a root that is not a temp directory at all;
/// see <see cref="IsTempRoot"/>.</item>
/// </list>
/// </para>
///
/// <para>
/// Two things it relies on rather than enforces. Ages compare filesystem write times against
/// <see cref="DateTimeOffset.UtcNow"/>, so a clock that jumped forward makes every owned entry look
/// abandoned, a live one included; the owned-name rule, the root guard and open handles bound what that
/// costs, and a clock that jumped backward merely sweeps nothing. And a production engine whose
/// <c>ScratchDirectory</c> was left at its default writes <c>darkfoto-scratch-&lt;session&gt;.dat</c>
/// straight into <c>%TEMP%</c>, inside this match set: it survives only because <c>ScratchFile</c> opens
/// it <c>FileShare.None</c>, which turns the delete into the sharing violation <c>TryDelete</c> absorbs.
/// <c>TempHygieneTests.LiveEngineScratchFile_SurvivesHoweverStaleItLooks</c> pins that dependency.
/// </para>
/// </summary>
public static partial class TempHygiene
{
    /// <summary>
    /// How old scratch must be before it is assumed abandoned. Generous on purpose: waiting an extra day
    /// is cheap, and deleting the recovery root of a test run happening right now is not.
    /// </summary>
    public static readonly TimeSpan DefaultMinimumAge = TimeSpan.FromHours(24);

    /// <summary>
    /// How old the GuiVerify transcript and failure captures must be before they are assumed read. A
    /// standalone run that fails on a Friday evening has these as its only record, and the first
    /// <c>dotnet test</c> on Monday must not be what destroys them.
    /// </summary>
    public static readonly TimeSpan EvidenceMinimumAge = TimeSpan.FromDays(14);

    private const string RecoveryRootVariable = "DARKFOTO_RECOVERY_ROOT";

    /// <summary>
    /// Fixed-name parents whose per-run GUID children are the real artifacts. These are judged by their
    /// children's ages, never their own: a container's write time refreshes every time a run adds a child,
    /// so it would almost never pass the age bar — and on the rare occasion it did, deleting it would take
    /// every live sibling with it.
    /// </summary>
    private static readonly string[] Containers =
    [
        "darkfoto-test-recovery",
        "darkfoto-guiverify-recovery",
        "darkfoto-preset-tests",
        "darkfoto-preset-seed",
        "darkfoto-recovery-guard-test",
    ];

    private static int s_started;

    /// <summary>
    /// A name darkfoto wrote: one of its prefixes, any dash-separated words, then a token only a machine
    /// produces. In order: <see cref="Path.GetRandomFileName"/>'s 8.3 form over its base-32 alphabet
    /// (<c>darkfoto-shell-zw4o2kbp.owb</c>, and every <c>CreateTempSubdirectory</c> caller); a GUID in
    /// either format, bare or with up to two extensions (<c>df-rawreopen-…</c>,
    /// <c>df-crash-inline-….session.json</c>); and, for files only, an engine session id
    /// (<c>darkfoto-scratch-….dat</c>) or a timestamp with an optional pid (the GuiVerify transcript and
    /// captures). Lower-case throughout because every producer is; nothing here case-folds.
    /// </summary>
    [GeneratedRegex(
        @"^(?:darkfoto|df)-(?:.*-)?(?:"
            + @"[a-z0-5]{8}\.[a-z0-5]{3}"
            + @"|(?:[0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})(?:\.[a-z0-9]{1,8}){0,2}"
            + @"|(?:[0-9a-f]{12}|[0-9]{8}-[0-9]{6}-[0-9]{3}(?:-[0-9]{1,10})?)(?:\.[a-z0-9]{1,8}){1,2}"
            + @")$"
    )]
    private static partial Regex OwnedName();

    /// <summary>
    /// The two files a GuiVerify run leaves for a person to read: <c>RunTranscript</c>'s
    /// <c>darkfoto-guiverify-run-&lt;timestamp&gt;-&lt;pid&gt;.log</c> and
    /// <c>CanvasSampling.DumpForDiagnosis</c>'s <c>darkfoto-guiverify-&lt;check&gt;-&lt;timestamp&gt;.png</c>.
    /// The timestamp is what marks them: the harness's scratch files under the same prefix carry GUIDs.
    /// </summary>
    [GeneratedRegex(
        @"^darkfoto-guiverify-(?:.*-)?[0-9]{8}-[0-9]{6}-[0-9]{3}(?:-[0-9]{1,10})?\.(?:log|png)$"
    )]
    private static partial Regex EvidenceName();

    /// <summary>
    /// Fire-and-forget sweep of the real temp root, safe to call from a module initializer. Runs off the
    /// calling thread because a first pass over a large <c>%TEMP%</c> would otherwise stall assembly load —
    /// including GuiVerify's, where that delay lands before any window exists. Runs at most once per
    /// process however many assemblies call it, and throws nothing: a hygiene pass must never be the
    /// reason a test run fails. Silently does nothing when <see cref="Path.GetTempPath"/> resolves to
    /// something that is not a temp directory; see <see cref="IsTempRoot"/>.
    ///
    /// <para>Call it before anything in the process redirects <c>DARKFOTO_RECOVERY_ROOT</c>. The value
    /// read here, synchronously, is the one the sweep protects, and the inherited value is the one that
    /// can name a store that is not ours.</para>
    /// </summary>
    public static void SweepInBackground()
    {
        if (Interlocked.Exchange(ref s_started, 1) != 0)
            return;

        string? protectedPath = Environment.GetEnvironmentVariable(RecoveryRootVariable);

        _ = Task.Run(() =>
        {
            try
            {
                string root = Path.GetTempPath();
                string?[] declared =
                [
                    Environment.GetEnvironmentVariable("TMP"),
                    Environment.GetEnvironmentVariable("TEMP"),
                    Environment.GetEnvironmentVariable("TMPDIR"),
                ];
                if (!IsTempRoot(root, declared))
                    return;

                Sweep(
                    root,
                    DefaultMinimumAge,
                    EvidenceMinimumAge,
                    DateTimeOffset.UtcNow,
                    protectedPath
                );
            }
            catch (Exception)
            {
                // Best effort by definition. There is no caller to report to and nothing to retry.
            }
        });
    }

    /// <summary>
    /// Whether <paramref name="root"/> may be swept as the temp root: its leaf is named <c>Temp</c> or
    /// <c>tmp</c>, or one of <paramref name="declaredTempPaths"/> (the values of <c>TMP</c>, <c>TEMP</c>
    /// and <c>TMPDIR</c>) names it. On Windows <see cref="Path.GetTempPath"/> falls back to the user
    /// profile and then the Windows directory when neither <c>TMP</c> nor <c>TEMP</c> is set — a stripped
    /// environment, a service account, a scheduled task — and a recursive delete must never run over
    /// either.
    /// </summary>
    public static bool IsTempRoot(string root, IEnumerable<string?> declaredTempPaths)
    {
        if (TryNormalize(root) is not { } full)
            return false;

        string leaf = Path.GetFileName(full);
        if (
            leaf.Equals("Temp", StringComparison.OrdinalIgnoreCase)
            || leaf.Equals("tmp", StringComparison.OrdinalIgnoreCase)
        )
            return true;

        foreach (string? declared in declaredTempPaths)
        {
            if (
                TryNormalize(declared) is { } declaredFull
                && declaredFull.Equals(full, StringComparison.OrdinalIgnoreCase)
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// Removes darkfoto-owned entries under <paramref name="tempRoot"/> last written at or before
    /// <paramref name="nowUtc"/> minus <paramref name="minimumAge"/> — minus
    /// <paramref name="evidenceMinimumAge"/> for the GuiVerify transcript and failure captures — leaving
    /// alone anything that is, contains, or lies under <paramref name="protectedPath"/>.
    /// </summary>
    /// <param name="tempRoot">The directory to sweep. A missing one is a no-op, not a failure.</param>
    /// <param name="minimumAge">How old scratch must be to be considered abandoned.</param>
    /// <param name="evidenceMinimumAge">How old a transcript or capture must be to be considered read.</param>
    /// <param name="nowUtc">Injected rather than read, so the age boundary is testable.</param>
    /// <param name="protectedPath">The recovery root in force, if any; see the type remarks.</param>
    /// <returns>How many leftover artifacts were removed. Emptied containers are not counted.</returns>
    public static int Sweep(
        string tempRoot,
        TimeSpan minimumAge,
        TimeSpan evidenceMinimumAge,
        DateTimeOffset nowUtc,
        string? protectedPath = null
    )
    {
        var root = new DirectoryInfo(tempRoot);
        if (!root.Exists)
            return 0;

        DateTime cutoff = (nowUtc - minimumAge).UtcDateTime;
        DateTime evidenceCutoff = (nowUtc - evidenceMinimumAge).UtcDateTime;
        string? protectedFull = TryNormalize(protectedPath);
        int removed = 0;

        foreach (FileSystemInfo entry in EnumerateOrEmpty(root))
        {
            if (IsReparsePoint(entry))
                continue;

            if (entry is DirectoryInfo dir && IsContainer(dir.Name))
            {
                removed += SweepContainer(dir, cutoff, protectedFull);
                continue;
            }

            if (!IsOwned(entry.Name) || Overlaps(entry.FullName, protectedFull))
                continue;

            DateTime bar = IsEvidence(entry.Name) ? evidenceCutoff : cutoff;
            if (entry.LastWriteTimeUtc > bar)
                continue;

            if (TryDelete(entry))
                removed++;
        }

        return removed;
    }

    /// <summary>
    /// Sweeps one container's children by their own ages, then removes the container if that emptied it,
    /// so the sweep does not trade every stale per-run directory for a permanent parent. That removal is
    /// deliberately non-recursive: the filesystem then refuses it atomically if a run created a child
    /// between the enumeration and the delete, where a recursive delete would take the live child too.
    /// </summary>
    private static int SweepContainer(
        DirectoryInfo container,
        DateTime cutoff,
        string? protectedFull
    )
    {
        int removed = 0;
        bool anyLeft = false;

        foreach (FileSystemInfo child in EnumerateOrEmpty(container))
        {
            if (
                IsReparsePoint(child)
                || Overlaps(child.FullName, protectedFull)
                || child.LastWriteTimeUtc > cutoff
                || !TryDelete(child)
            )
            {
                anyLeft = true;
                continue;
            }
            removed++;
        }

        if (!anyLeft && !Overlaps(container.FullName, protectedFull))
            TryDeleteEmpty(container);

        return removed;
    }

    private static bool IsOwned(string name) => OwnedName().IsMatch(name);

    private static bool IsEvidence(string name) => EvidenceName().IsMatch(name);

    private static bool IsContainer(string name) =>
        Containers.Contains(name, StringComparer.Ordinal);

    private static bool IsReparsePoint(FileSystemInfo entry) =>
        (entry.Attributes & FileAttributes.ReparsePoint) != 0;

    /// <summary>
    /// True when <paramref name="fullPath"/> is <paramref name="protectedFull"/>, lies under it, or has it
    /// somewhere beneath. Case-insensitive on every platform: over-protecting a path on a case-sensitive
    /// filesystem costs a leftover, under-protecting one on Windows costs a store.
    /// </summary>
    private static bool Overlaps(string fullPath, string? protectedFull)
    {
        if (protectedFull is null)
            return false;

        string path = Path.TrimEndingDirectorySeparator(fullPath);
        return path.Equals(protectedFull, StringComparison.OrdinalIgnoreCase)
            || IsUnder(path, protectedFull)
            || IsUnder(protectedFull, path);
    }

    private static bool IsUnder(string path, string ancestor)
    {
        if (
            path.Length <= ancestor.Length
            || !path.StartsWith(ancestor, StringComparison.OrdinalIgnoreCase)
        )
            return false;

        char next = path[ancestor.Length];
        return Path.EndsInDirectorySeparator(ancestor)
            || next == Path.DirectorySeparatorChar
            || next == Path.AltDirectorySeparatorChar;
    }

    /// <summary>
    /// Full and free of a trailing separator, or null for a value that is unset or is not a path at all —
    /// an environment variable can hold anything.
    /// </summary>
    private static string? TryNormalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    private static FileSystemInfo[] EnumerateOrEmpty(DirectoryInfo dir)
    {
        try
        {
            // Materialised before anything is deleted: enumerating lazily while removing entries from the
            // same directory is exactly the shape that makes a directory walk skip siblings.
            return dir.GetFileSystemInfos();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Best-effort delete. A leftover another process still holds open is simply left for the next run —
    /// one locked entry must not abort the pass, since the pass runs at assembly load and a throw here
    /// would take down every test in the assembly.
    /// </summary>
    private static bool TryDelete(FileSystemInfo entry)
    {
        try
        {
            if (entry is DirectoryInfo dir)
                dir.Delete(recursive: true);
            else
                entry.Delete();
            return true;
        }
        // Both, matching DevelopPresetStoreTests' own note: a recursive delete on Windows also throws
        // UnauthorizedAccessException (v0.23 finding 7). Do not narrow it.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDeleteEmpty(DirectoryInfo container)
    {
        try
        {
            container.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
