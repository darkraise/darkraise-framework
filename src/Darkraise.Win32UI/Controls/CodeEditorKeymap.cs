namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;

/// <summary>
/// One or two key strokes naming an editor command. A single stroke leaves <see cref="Second"/>
/// null; a two-stroke sequence is Visual Studio's shape — a first stroke that arms a pending prefix,
/// then the stroke that completes it.
/// <para>
/// The text form is the storage form, as it is for <see cref="KeyChord"/>: the strokes' own
/// spellings joined by a comma and a space, so a settings file can be split on that pair without
/// mistaking the comma KEY (<c>Ctrl+,</c>) for the separator.
/// </para>
/// </summary>
public readonly record struct KeySequence(KeyChord First, KeyChord? Second)
{
    /// <summary>A single-stroke sequence.</summary>
    public KeySequence(KeyChord first)
        : this(first, null) { }

    /// <summary>Whether a second stroke has to arrive before this sequence means anything.</summary>
    public bool IsTwoStroke => Second is not null;

    /// <summary>The canonical text for this sequence.</summary>
    public string Format() => Second is { } second ? $"{First.Format()}, {second.Format()}" : First.Format();
}

/// <summary>
/// A shipped set of bindings. <see cref="Current"/> is what this editor has always done, broad
/// modifier tests and all; <see cref="VisualStudio2022"/> is the exact-chord map built from
/// Microsoft's General profile. A preset is a policy as well as a table — Copy's no-selection
/// behaviour differs between the two — so the editor keeps the preset alongside its bindings.
/// </summary>
public enum CodeEditorPreset
{
    /// <summary>The bindings this editor shipped with.</summary>
    Current,

    /// <summary>Visual Studio 2022's General profile, for the editor commands this control has.</summary>
    VisualStudio2022,
}

/// <summary>One command reachable by one sequence. A command may hold several, which is what an
/// alias is; a sequence may hold only one, which is what <see cref="CodeEditorKeymap.Validate"/>
/// enforces.</summary>
public sealed record CodeEditorBinding(CodeEditorCommand Command, KeySequence Sequence);

/// <summary>
/// Two bindings that cannot both be honoured. <see cref="Existing"/> is the one that came first in
/// the list and <see cref="Incoming"/> the one that collided with it, so a settings page can offer
/// "replace <see cref="Existing"/>?" without deciding the order itself.
/// </summary>
public sealed record KeymapConflict(CodeEditorCommand Existing, CodeEditorCommand Incoming, string Reason);

/// <summary>
/// Validation for a keymap, separate from the editor that runs one: a settings page has to be able
/// to reject an edit before anything is applied, and the editor has to be able to refuse a map
/// without half-installing it.
/// </summary>
public static class CodeEditorKeymap
{
    /// <summary>
    /// Every pair of bindings that cannot coexist. Empty means the list can be installed.
    /// <para>
    /// Two things collide: the same sequence bound to two different commands, and a single stroke
    /// that is also the first stroke of a two-stroke sequence — the single stroke would fire and the
    /// sequence could never complete. Aliases (one command, several sequences) and sequences sharing
    /// only their first stroke are the normal shape of a keymap, not collisions.
    /// </para>
    /// <para>
    /// What is NOT checked here is the application's own shortcuts: this list does not know which
    /// window it will be installed into, so a prefix that shadows an app-level accelerator is the
    /// settings adapter's conflict to find, where that scope is known.
    /// </para>
    /// </summary>
    public static IReadOnlyList<KeymapConflict> Validate(IReadOnlyList<CodeEditorBinding> bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        var conflicts = new List<KeymapConflict>();
        for (int i = 0; i < bindings.Count; i++)
        {
            for (int j = i + 1; j < bindings.Count; j++)
            {
                var existing = bindings[i];
                var incoming = bindings[j];

                // The same binding written twice is one binding. A settings file that lists it in
                // both a preset and an override says nothing contradictory.
                if (existing.Sequence == incoming.Sequence && existing.Command == incoming.Command)
                    continue;

                if (Collision(existing.Sequence, incoming.Sequence) is { } reason)
                    conflicts.Add(new KeymapConflict(existing.Command, incoming.Command, reason));
            }
        }

        return conflicts;
    }

    private static string? Collision(KeySequence existing, KeySequence incoming)
    {
        if (existing == incoming)
            return $"{existing.Format()} is bound to two commands.";

        if (existing.First != incoming.First)
            return null;

        // Same first stroke, different sequences. Two two-stroke sequences sharing a prefix is what a
        // prefix is FOR; one of each is the unreachable case.
        if (existing.IsTwoStroke == incoming.IsTwoStroke)
            return null;

        var (single, sequence) = existing.IsTwoStroke ? (incoming, existing) : (existing, incoming);
        return $"{sequence.Format()} can never complete: {single.Format()} is already a shortcut on its own.";
    }
}
