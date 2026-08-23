namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Derive;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

/// <summary>
/// Turns one opaque code block into the node graph that emits it, where — and only where — the result
/// provably re-emits the same text.
/// <para/>
/// The emitter writes every statement before any if-block, so a block interleaving the two cannot be
/// expressed as a graph at all. That is why every attempt is verified and reverted rather than trusted,
/// and why staying opaque is a supported outcome rather than a fault worth reporting.
/// </summary>
public static class ScriptBlockDecomposer
{
    public static bool TryDecompose(ScriptSourceDocument document, ScriptObject opaque, string level, string emitted)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(opaque);

        int objectMark = document.Objects.Count;
        int linkMark = document.Links.Count;
        var original = opaque.Payload.TryGetValue("Code", out var code) ? code : default;

        if (Build(document, opaque, level) && Reproduces(document, opaque, level, emitted))
            return true;

        // Revert completely: everything this attempt appended, and the node's own code.
        document.Objects.RemoveRange(objectMark, document.Objects.Count - objectMark);
        document.Links.RemoveRange(linkMark, document.Links.Count - linkMark);
        opaque.Payload["Code"] = original;
        return false;
    }

    private static bool Reproduces(ScriptSourceDocument document, ScriptObject root, string level, string emitted)
    {
        try
        {
            return string.Equals(
                new ScriptCodeEmitter(ScriptCompileContext.Create(document)).EmitRoot(root, level),
                emitted,
                StringComparison.Ordinal
            );
        }
        catch (ResFormatException)
        {
            // A cycle among code nodes, which the emitter refuses rather than following. Reverting is
            // the right answer; the opaque block it goes back to has no cycle to find.
            return false;
        }
    }

    /// <summary>
    /// Splits the node's code into the segments the emitter would have produced, and rebuilds them as
    /// nodes. Returns false the moment it meets something it does not recognise, which sends the whole
    /// block back to being opaque.
    /// <para/>
    /// The code here is DE-INDENTED — <c>ScriptBlockShape.Deindent</c> already stripped the level from
    /// every line — so an emitted block starts at column zero and its body carries exactly one
    /// <c>ScriptCodeEmitter.Indent</c>. That is why the recursion strips <c>Indent</c> rather than
    /// tracking an absolute level.
    /// </summary>
    private static bool Build(ScriptSourceDocument document, ScriptObject opaque, string level) =>
        Populate(document, opaque, ScriptPayload.JoinedText(opaque.Payload, "Code"), ownerTakesFirst: true);

    private static bool Populate(ScriptSourceDocument document, ScriptObject owner, string body, bool ownerTakesFirst)
    {
        var statements = ScriptStatementScanner.Scan(body);
        if (statements.Count == 0)
            return false;

        // Nothing to gain, and rebuilding a single statement as itself would churn the document for a
        // graph identical to the one it started with.
        if (ownerTakesFirst && statements.Count == 1 && statements[0].Kind == ScriptStatementKind.Simple)
            return false;

        var current = owner;
        bool ownerFilled = !ownerTakesFirst;

        for (int i = 0; i < statements.Count; i++)
        {
            string text = Trimmed(statements[i].Text);

            if (TryBlock(text, out string keyword, out string condition, out string inner))
            {
                var block = Add(document, keyword == "while" ? "Twhile" : "Tif");
                ScriptPayload.SetLines(block.Payload, "Code", condition.Split("\r\n"));
                Join(document, current, block);

                // A block's body is emitted one Indent deeper, so the recursion sees it de-indented the
                // same way this level already is.
                string? unwrapped = ScriptBlockShape.Deindent(inner, ScriptCodeEmitter.Indent);
                if (unwrapped is null || !Populate(document, block, unwrapped, ownerTakesFirst: false))
                    return false;

                continue;
            }

            // EmitStateChanges writes ChangeState(n) AND exit; from one link, always both and always
            // the index form. Recognising the call alone would re-emit a stray exit; and revert.
            if (i + 1 < statements.Count && TryStateIndex(text, out int index) && Trimmed(statements[i + 1].Text) == "exit;")
            {
                var states = document.Objects.Where(o => o.Type == "TState").OrderBy(o => o.Id).ToList();
                if (index < 0 || index >= states.Count)
                    return false;

                Join(document, current, states[index]);
                i++; // the exit; belongs to the link, not to the code
                continue;
            }

            if (statements[i].Kind != ScriptStatementKind.Simple)
                return false;

            if (!ownerFilled)
            {
                ScriptPayload.SetLines(owner.Payload, "Code", text.Split("\r\n"));
                ownerFilled = true;
                continue;
            }

            var node = Add(document, "Top");
            ScriptPayload.SetLines(node.Payload, "Code", text.Split("\r\n"));
            Join(document, current, node);

            // Chained, not fanned out: EmitStatements walks a node's own Top targets, so a flat fan
            // would emit them all from one parent and lose the order the positions encode.
            current = node;
        }

        return ownerFilled;
    }

    /// <summary>A statement carries its own trailing line break; the emitter's Prefix adds one back, so
    /// the stored Code must not keep it.</summary>
    private static string Trimmed(string text) => text.TrimEnd('\r', '\n');

    /// <summary>
    /// Matches the exact block shape <c>ScriptCodeEmitter.Block</c> writes: the keyword, an opening
    /// paren with NO space before it, the condition, <c>") {"</c>, the body, and a closing brace on its
    /// own line. A source that wrote <c>if (x)</c> with a space does not match, and must not —
    /// re-emitting it would drop the space and change the bytes.
    /// </summary>
    private static bool TryBlock(string text, out string keyword, out string condition, out string inner)
    {
        keyword =
            text.StartsWith("if(", StringComparison.Ordinal) ? "if"
            : text.StartsWith("while(", StringComparison.Ordinal) ? "while"
            : string.Empty;
        condition = string.Empty;
        inner = string.Empty;

        if (keyword.Length == 0 || !text.EndsWith("}", StringComparison.Ordinal))
            return false;

        int open = keyword.Length;
        int close = MatchingParen(text, open);
        const string Head = ") {\r\n";
        if (close < 0 || !text.AsSpan(close).StartsWith(Head, StringComparison.Ordinal))
            return false;

        condition = text[(open + 1)..close];
        inner = text[(close + Head.Length)..^1]; // everything up to the closing brace's own line
        return true;
    }

    private static int MatchingParen(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            // Quote-aware: a condition may carry a literal holding a paren of its own.
            if (text[i] is '\'' or '"')
            {
                int end = text.IndexOf(text[i], i + 1);
                if (end < 0)
                    return -1;

                i = end;
                continue;
            }

            if (text[i] == '(')
            {
                depth++;
            }
            else if (text[i] == ')' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool TryStateIndex(string text, out int index)
    {
        index = -1;
        const string Open = "ChangeState(";
        if (!text.StartsWith(Open, StringComparison.Ordinal) || !text.EndsWith(");", StringComparison.Ordinal))
            return false;

        // Index form only. The emitter never writes a name, so a name-form call cannot be reproduced
        // from a link and stays an ordinary statement.
        return int.TryParse(text[Open.Length..^2], NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    private static ScriptObject Add(ScriptSourceDocument document, string type)
    {
        var node = new ScriptObject
        {
            Id = document.Objects.Count == 0 ? 0 : document.Objects.Max(o => o.Id) + 1,
            Type = type,
            Name = string.Empty,
            Category = ScriptCategories.CategoryFor(type) ?? string.Empty,

            // Ascending, so the emitter's position sort reproduces creation order.
            PosY = document.Objects.Count * 40,
        };

        document.Objects.Add(node);
        return node;
    }

    private static void Join(ScriptSourceDocument document, ScriptObject begin, ScriptObject end) =>
        document.Links.Add(
            new ScriptLink
            {
                Begin = begin.Id,
                End = end.Id,

                // Statement chaining and if-block nesting: these ARE the execution flow, so they are
                // the links that most need a head. See ScriptDeriver.Join for why the binary cannot
                // tell us and why true is the corpus-supported default.
                Arrow = true,
            }
        );
}
