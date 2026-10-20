using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;

namespace Darkraise.Imaging.Editor;

/// <summary>The command search's sections, in the order they are listed (spec §8.1).</summary>
internal enum CommandSearchGroup
{
    Recent,
    Adjustments,
    Tools,
    Commands,
}

/// <summary>One thing the command search can run.</summary>
/// <param name="Key">
/// What <see cref="EditorSettings.RecentCommands"/> stores for it: a command's id name, <c>tool:</c> and a tool id, or
/// <c>preset:</c>, a kind and a preset name.
/// </param>
/// <param name="Group">The section it is listed under when it is not recent.</param>
/// <param name="Title">What its row says; the query is matched against it.</param>
/// <param name="Path">Where it lives in the menus ("Layer › Layer Mask"), matched with less weight; null for none.</param>
/// <param name="Chord">Its effective chord, as text, or null.</param>
/// <param name="Run">Runs it.</param>
internal sealed record CommandSearchEntry(
    string Key,
    CommandSearchGroup Group,
    string Title,
    string? Path,
    string? Chord,
    Func<Task> Run
);

/// <summary>A run of a title's characters that the query matched, drawn bold.</summary>
internal readonly record struct CommandSearchRange(int Start, int Length);

/// <summary>An entry that matched: the section it is listed under, its score and its title's matched ranges.</summary>
internal sealed record CommandSearchResult(
    CommandSearchEntry Entry,
    CommandSearchGroup Group,
    int Score,
    ImmutableArray<CommandSearchRange> Bold
);

/// <summary>What the command search lists, read each time it opens.</summary>
/// <param name="Commands">The workspace's dispatcher: what is registered, and what can run now.</param>
/// <param name="Menus">The workspace's menus, for titles and paths.</param>
/// <param name="Shortcuts">The effective chords.</param>
/// <param name="Rail">The rail's tool groups.</param>
/// <param name="SelectTool">Selects a tool.</param>
/// <param name="AddAdjustment">Adds an adjustment layer from a preset, or null to list the plain New Adjustment commands.</param>
/// <param name="HostTitles">The host's titles for its own commands (<see cref="EditorSessionOptions.CommandTitles"/>).</param>
internal sealed record CommandSearchSources(
    CommandDispatcher Commands,
    ImmutableArray<EditorMenuItem> Menus,
    IReadOnlyList<EffectiveShortcut> Shortcuts,
    IReadOnlyList<ToolGroup> Rail,
    Action<ToolId> SelectTool,
    Func<AdjustmentKind, AdjustmentPreset, Task>? AddAdjustment,
    Func<CommandId, string?>? HostTitles
);

/// <summary>The command search's sources, matching and ranking (spec §8.1). Pure: the view and the workspace hold the state.</summary>
internal static class CommandSearchModel
{
    /// <summary>The most results listed at once.</summary>
    public const int MaxResults = 40;

    /// <summary>The ids the editor never registers itself: a host's File, Help and diagnostics commands.</summary>
    internal static readonly ImmutableHashSet<CommandId> HostCommands =
    [
        CommandId.NewDocument,
        CommandId.Open,
        CommandId.Save,
        CommandId.SaveAs,
        CommandId.ExportAs,
        CommandId.CloseDocument,
        CommandId.Exit,
        CommandId.ShowShortcutCheatSheet,
        CommandId.OpenLogFolder,
        CommandId.ShowAbout,
    ];

    // A held key is not something to run, the search does not list itself, and the two focus ids are the Layers
    // panel's own switch between a layer and its mask.
    private static readonly ImmutableHashSet<CommandId> NotListed =
    [
        CommandId.TemporaryPan,
        CommandId.CommandSearch,
        CommandId.FocusLayerContent,
        CommandId.FocusLayerMask,
    ];

    /// <summary>Everything the search can run right now, in no particular order.</summary>
    public static ImmutableArray<CommandSearchEntry> Collect(CommandSearchSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var commands = sources.Commands;

        var chords = new Dictionary<CommandId, string>();
        foreach (var shortcut in sources.Shortcuts)
            chords.TryAdd(shortcut.Binding.Command, KeyChordText.Format(shortcut.Binding.Chord));
        string? ChordFor(CommandId id) => chords.GetValueOrDefault(id);
        bool Runnable(CommandId id) => commands.IsRegistered(id) && commands.CanExecute(id);

        var entries = ImmutableArray.CreateBuilder<CommandSearchEntry>();

        var newAdjustments = new HashSet<CommandId>();
        foreach (var kind in AdjustmentDefaults.Tier1)
        {
            var id = AdjustmentCoordinator.CommandFor(kind);
            newAdjustments.Add(id);
            if (sources.AddAdjustment is not { } add || !Runnable(id))
                continue;
            string name = AdjustmentDefaults.NameFor(kind);
            foreach (var preset in AdjustmentDefaults.PresetsFor(kind))
                entries.Add(
                    new CommandSearchEntry(
                        $"preset:{kind}:{preset.Name}",
                        CommandSearchGroup.Adjustments,
                        $"{name}: {preset.Name}",
                        null,
                        null,
                        () => add(kind, preset)
                    )
                );
        }

        var toolCommands = new HashSet<CommandId>();
        foreach (var group in sources.Rail)
        {
            toolCommands.Add(group.Command);
            foreach (var tool in group.Variants)
                entries.Add(
                    new CommandSearchEntry(
                        "tool:" + tool,
                        CommandSearchGroup.Tools,
                        ToolRailView.ToolNameFor(tool),
                        null,
                        ChordFor(group.Command),
                        () =>
                        {
                            sources.SelectTool(tool);
                            return Task.CompletedTask;
                        }
                    )
                );
        }

        var menuTitles = MenuTitles(sources.Menus);
        foreach (var id in Enum.GetValues<CommandId>())
        {
            if (NotListed.Contains(id) || toolCommands.Contains(id) || !Runnable(id))
                continue;
            if (sources.AddAdjustment is not null && newAdjustments.Contains(id))
                continue;

            string? title;
            string? path = null;
            if (menuTitles.TryGetValue(id, out var menu))
                (title, path) = menu;
            else if (HostCommands.Contains(id))
                title = sources.HostTitles?.Invoke(id);
            else
                title = CommandLabel.For(id);
            if (string.IsNullOrWhiteSpace(title))
                continue;

            var command = id;
            entries.Add(
                new CommandSearchEntry(
                    id.ToString(),
                    CommandSearchGroup.Commands,
                    title,
                    path,
                    ChordFor(id),
                    () => commands.InvokeAsync(command)
                )
            );
        }

        return entries.ToImmutable();
    }

    /// <summary>
    /// How well <paramref name="query"/> matches a title, or null when one of its words matches nowhere. Each word must
    /// start an unused word of the title, else start a word of <paramref name="path"/>, else sit inside the title; a
    /// single word that does none of those may spell the initials of the title's first words. Case is ignored. An
    /// empty query matches everything with score zero.
    /// </summary>
    public static (int Score, ImmutableArray<CommandSearchRange> Bold)? Match(string query, string title, string? path)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return (0, []);

        var titleWords = WordsOf(title);
        var pathWords = path is null ? new List<(int Start, int Length)>() : WordsOf(path);
        var used = new bool[titleWords.Count];
        var bold = new List<CommandSearchRange>();
        int score = 0;
        foreach (var word in words)
        {
            int hit = PrefixHit(title, titleWords, word, used);
            if (hit >= 0)
            {
                used[hit] = true;
                var (start, length) = titleWords[hit];
                score += 10 + (hit == 0 ? 4 : 0) + (length == word.Length ? 2 : 0);
                bold.Add(new CommandSearchRange(start, word.Length));
                continue;
            }
            if (path is not null && PrefixHit(path, pathWords, word, null) >= 0)
            {
                score += 4;
                continue;
            }
            int inside = title.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            if (inside >= 0)
            {
                score += 3;
                bold.Add(new CommandSearchRange(inside, word.Length));
                continue;
            }
            return words.Length == 1 ? Initials(title, titleWords, word) : null;
        }

        // The words rejoined with single spaces: the query's own spacing is not part of what the person asked for.
        if (string.Equals(title, string.Join(' ', words), StringComparison.OrdinalIgnoreCase))
            score += 20;
        return (score, Merge(bold));
    }

    /// <summary>
    /// The entries that match <paramref name="query"/>, in display order: the recent ones first in recency order, then
    /// Adjustments, Tools and Commands, each by score and then title. An empty query lists only the recent entries.
    /// </summary>
    public static ImmutableArray<CommandSearchResult> Rank(
        string query,
        IEnumerable<CommandSearchEntry> entries,
        ImmutableArray<string> recent
    )
    {
        ArgumentNullException.ThrowIfNull(entries);
        bool empty = string.IsNullOrWhiteSpace(query);
        var recency = recent.IsDefault ? ImmutableArray<string>.Empty : recent;

        var listed = new List<(CommandSearchResult Result, int Recency)>();
        foreach (var entry in entries)
        {
            int index = recency.IndexOf(entry.Key);
            if (empty && index < 0)
                continue;
            if (Match(query, entry.Title, entry.Path) is not { } match)
                continue;
            var group = index >= 0 ? CommandSearchGroup.Recent : entry.Group;
            listed.Add((new CommandSearchResult(entry, group, match.Score, match.Bold), index));
        }

        return
        [
            .. listed
                .OrderBy(r => r.Result.Group)
                .ThenBy(r => r.Result.Group == CommandSearchGroup.Recent ? r.Recency : 0)
                .ThenByDescending(r => r.Result.Score)
                .ThenBy(r => r.Result.Entry.Title, StringComparer.OrdinalIgnoreCase)
                .Take(MaxResults)
                .Select(r => r.Result),
        ];
    }

    /// <summary><paramref name="recent"/> with <paramref name="key"/> moved or added to the front, at most <see cref="EditorSettings.MaxRecentCommands"/>.</summary>
    public static ImmutableArray<string> PushRecent(ImmutableArray<string> recent, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var next = ImmutableArray.CreateBuilder<string>(EditorSettings.MaxRecentCommands);
        next.Add(key);
        foreach (var other in recent.IsDefault ? ImmutableArray<string>.Empty : recent)
            if (other != key && next.Count < EditorSettings.MaxRecentCommands)
                next.Add(other);
        return next.ToImmutable();
    }

    // Each bound row's text with a trailing ellipsis dropped, and the submenus above it as its path. A command bound
    // twice keeps its first row.
    private static Dictionary<CommandId, (string Title, string? Path)> MenuTitles(ImmutableArray<EditorMenuItem> menus)
    {
        var titles = new Dictionary<CommandId, (string Title, string? Path)>();

        void Walk(EditorMenuItem item, string? path)
        {
            if (item.IsSeparator)
                return;
            if (item.Command is { } id)
            {
                titles.TryAdd(id, (item.Text.TrimEnd('…'), path));
                return;
            }
            if (!item.HasChildren)
                return;
            string here = path is null ? item.Text : $"{path} › {item.Text}";
            foreach (var child in item.Children)
                Walk(child, here);
        }

        foreach (var menu in menus.IsDefault ? ImmutableArray<EditorMenuItem>.Empty : menus)
            Walk(menu, null);
        return titles;
    }

    private static List<(int Start, int Length)> WordsOf(string text)
    {
        var words = new List<(int Start, int Length)>();
        int i = 0;
        while (i < text.Length)
        {
            if (!char.IsLetterOrDigit(text[i]))
            {
                i++;
                continue;
            }
            int start = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
                i++;
            words.Add((start, i - start));
        }
        return words;
    }

    private static int PrefixHit(string text, List<(int Start, int Length)> words, string word, bool[]? used)
    {
        for (int i = 0; i < words.Count; i++)
        {
            if (used is not null && used[i])
                continue;
            var (start, length) = words[i];
            if (
                length >= word.Length
                && string.Compare(text, start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0
            )
                return i;
        }
        return -1;
    }

    private static (int Score, ImmutableArray<CommandSearchRange> Bold)? Initials(
        string title,
        List<(int Start, int Length)> words,
        string query
    )
    {
        if (query.Length < 2 || query.Length > words.Count)
            return null;
        var bold = ImmutableArray.CreateBuilder<CommandSearchRange>(query.Length);
        for (int i = 0; i < query.Length; i++)
        {
            if (char.ToUpperInvariant(title[words[i].Start]) != char.ToUpperInvariant(query[i]))
                return null;
            bold.Add(new CommandSearchRange(words[i].Start, 1));
        }
        return (6, bold.MoveToImmutable());
    }

    private static ImmutableArray<CommandSearchRange> Merge(List<CommandSearchRange> ranges)
    {
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = ImmutableArray.CreateBuilder<CommandSearchRange>(ranges.Count);
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].Start + merged[^1].Length)
            {
                var last = merged[^1];
                int end = Math.Max(last.Start + last.Length, range.Start + range.Length);
                merged[^1] = new CommandSearchRange(last.Start, end - last.Start);
            }
            else
            {
                merged.Add(range);
            }
        }
        return merged.ToImmutable();
    }
}
