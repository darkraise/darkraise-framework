// src/Darkraise.Imaging.Editor/Input/ShortcutResolver.cs
using System.Collections.Immutable;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor.Input;

/// <summary>
/// The single implementation of "user overrides claim their chord first, then defaults fill what is
/// left". <see cref="ShortcutManager"/> resolves dispatch from it and the Preferences ▸ Shortcuts page
/// resolves its list from it; duplicating the rules in either place would let the editor show a
/// binding that will not fire.
/// </summary>
public static class ShortcutResolver
{
    /// <param name="overrides">
    /// CommandId name to chord string, as persisted in DarkfotoSettings.Shortcuts. A null value unbinds
    /// the command; an unparseable value is ignored so one bad row cannot disable the whole table.
    /// </param>
    /// <param name="isEnabled">
    /// Which commands may hold a chord. A refused command gets no entry and claims no chord, by default or by
    /// override, so its key stays free. Null means every command.
    /// </param>
    /// <returns>
    /// One entry per command that ends up with a live chord, chords unique across the result. A command
    /// that is explicitly unbound, or whose default chord an override took, produces no entry at all.
    /// </returns>
    public static ImmutableArray<EffectiveShortcut> Resolve(
        ImmutableDictionary<string, string?>? overrides,
        Func<CommandId, bool>? isEnabled = null
    )
    {
        var claimed = new HashSet<KeyChord>();
        var effective = ImmutableArray.CreateBuilder<EffectiveShortcut>(ShortcutTable.Defaults.Length);

        // Pass 1: overrides claim their chord first, so an override always beats a default —
        // including a default belonging to a DIFFERENT command that happens to sit on the same key.
        foreach (var b in ShortcutTable.Defaults)
        {
            if (isEnabled is not null && !isEnabled(b.Command))
                continue;
            if (overrides is null || !overrides.TryGetValue(b.Command.ToString(), out var text))
                continue; // no override recorded for this command; the defaults pass handles it
            if (text is null)
                continue; // explicitly unbound; claims nothing
            if (!TryParseChord(text, out var chord))
                continue; // malformed; falls through to the defaults pass below
            if (claimed.Add(chord))
                effective.Add(new EffectiveShortcut(b with { Chord = chord }, IsUserOverride: true));
        }

        // Pass 2: defaults fill only what overrides left free. A default whose chord an override
        // already claimed is displaced — it stays unbound rather than silently winning by table order.
        foreach (var b in ShortcutTable.Defaults)
        {
            if (isEnabled is not null && !isEnabled(b.Command))
                continue;
            if (overrides is not null && overrides.TryGetValue(b.Command.ToString(), out var text))
            {
                if (text is null)
                    continue; // explicitly unbound
                if (TryParseChord(text, out _))
                    continue; // already resolved by the overrides pass above
            }
            if (claimed.Add(b.Chord))
                effective.Add(new EffectiveShortcut(b, IsUserOverride: false));
        }

        return effective.ToImmutable();
    }

    /// <summary>The non-throwing form of <see cref="KeyChord.Parse"/>, which rejects both null/blank text and keys outside the grammar.</summary>
    public static bool TryParseChord(string? text, out KeyChord chord)
    {
        try
        {
            chord = KeyChord.Parse(text!);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            chord = default;
            return false;
        }
    }

    /// <summary>The chord <see cref="ShortcutTable.Defaults"/> ships for a command, or null when it ships none.</summary>
    public static KeyChord? DefaultChordFor(CommandId command)
    {
        foreach (var b in ShortcutTable.Defaults)
        {
            if (b.Command == command)
                return b.Chord;
        }
        return null;
    }
}
