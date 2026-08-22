namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Edit;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// <c>DMsg.Num</c> and <c>AMsg.Num</c> maintenance.
/// <para/>
/// The invariant is per DOCUMENT, not per dialog. Measured across all 213 authored sources: every one
/// of the 156 files carrying dialogue numbers its <c>TDialogMsg</c> objects <c>0..n-1</c> in ascending
/// <c>#</c> order, and its <c>TDialogAnswer</c> objects the same, with no exceptions. Every
/// per-dialog grouping that was tried fails on most of the corpus — one link hop holds for 38 of 322
/// groups, the parent chain for 141 of 433 — so an editor that renumbered per dialog would break
/// files it never touched.
/// </summary>
public static class ScriptOrdinals
{
    private const string MessageKey = "DMsg.Num";
    private const string AnswerKey = "AMsg.Num";

    /// <summary>Renumber both sequences, returning whether anything actually moved. Idempotent, so a
    /// caller may run it after every insertion and deletion without producing spurious edits.</summary>
    public static bool Renumber(ScriptSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        bool changed = Renumber(document, "TDialogMsg", MessageKey);

        // Deliberately not short-circuited: answers must be renumbered whether or not the messages
        // moved.
        return Renumber(document, "TDialogAnswer", AnswerKey) || changed;
    }

    /// <summary>Every way the document departs from the invariant, phrased for a diagnostics list.</summary>
    public static IReadOnlyList<string> Violations(ScriptSourceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var problems = new List<string>();
        Inspect(document, "TDialogMsg", MessageKey, problems);
        Inspect(document, "TDialogAnswer", AnswerKey, problems);
        return problems;
    }

    private static bool Renumber(ScriptSourceDocument document, string type, string key)
    {
        bool changed = false;
        int ordinal = 0;
        foreach (var node in document.Objects.Where(o => o.Type == type).OrderBy(o => o.Id))
        {
            // The stored shape is a STRING in every corpus file, so the comparison reads through
            // ScriptPayload rather than off the raw element.
            if (ScriptPayload.Int(node.Payload, key, -1) != ordinal)
            {
                ScriptPayload.SetText(node.Payload, key, ordinal.ToString(CultureInfo.InvariantCulture));
                changed = true;
            }

            ordinal++;
        }

        return changed;
    }

    private static void Inspect(ScriptSourceDocument document, string type, string key, List<string> problems)
    {
        var values = document
            .Objects.Where(o => o.Type == type)
            .OrderBy(o => o.Id)
            .Select(o => ScriptPayload.Int(o.Payload, key, -1))
            .ToList();

        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] != i)
            {
                problems.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{type} #{i} carries {key} {values[i]}; the sequence expects {i}"
                    )
                );
            }
        }
    }
}
