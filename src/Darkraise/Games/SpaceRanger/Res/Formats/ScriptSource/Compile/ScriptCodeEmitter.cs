namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

/// <summary>
/// Renders a graph of code nodes into the flat text a compiled section holds. The walk follows
/// outgoing links from each root, so a node's children are its successors, not its <c>Parent</c>.
/// </summary>
public sealed class ScriptCodeEmitter
{
    public const string Indent = "  ";
    public const string BaseLevel = "  ";

    private static readonly Dictionary<string, JsonElement> NoPayload = [];

    private readonly ScriptCompileContext context;
    private readonly IList<string>? diagnostics;

    /// <summary>The nodes on the current walk, by id. A path rather than a visited set, because a
    /// node reachable from two siblings is legally emitted twice and only a node reachable from
    /// itself is a cycle.</summary>
    private readonly HashSet<int> walking = [];

    /// <summary>
    /// The diagnostics list is optional because several call sites construct an emitter directly to
    /// assert on emitted text and have nothing to collect into. A null sink drops the message rather
    /// than forcing every one of them to pass a list they would then ignore.
    /// </summary>
    public ScriptCodeEmitter(ScriptCompileContext context, IList<string>? diagnostics = null)
    {
        this.context = context;
        this.diagnostics = diagnostics;
    }

    /// <summary>Names an object exactly the way <c>ScriptCompiler.Compilation.Where</c> does, so one
    /// message shape reaches the problems panel however it was produced.</summary>
    private static string Where(ScriptObject obj) => $"{obj.Type} '{obj.Name}' (#{obj.Id})";

    private void Report(string message) => diagnostics?.Add(message);

    /// <summary>Applies the escapes a code string uses for characters the .scr text cannot hold.</summary>
    public static string ToCodeText(string value) =>
        value.Replace("\r\n", "<br>").Replace("\"", "~quot~").Replace("'", "~apostrophe~");

    public string EmitSection(IEnumerable<ScriptObject> roots)
    {
        var builder = new StringBuilder();
        foreach (var root in roots)
        {
            builder.Append(EmitRoot(root, BaseLevel));
        }

        return builder.ToString();
    }

    public string EmitRoot(ScriptObject node, string level) =>
        node.Type switch
        {
            "Top" => Prefix(StatementText(node), level) + EmitChildren(node, level),
            "Tif" => Block(node, level, "if"),
            "Twhile" => Block(node, level, "while"),
            _ => string.Empty,
        };

    /// <summary>
    /// Nothing in the document model forbids a link cycle among code nodes, and an editor that lets
    /// a user drag a link can author one. Following it exhausts the stack, and a
    /// StackOverflowException cannot be caught, so the caller would get no failure at all — only a
    /// vanished process. Refusing is the only outcome that can be reported.
    /// </summary>
    public string EmitChildren(ScriptObject node, string level)
    {
        if (!walking.Add(node.Id))
        {
            throw new ResFormatException(
                "scr",
                0,
                $"{node.Type} '{node.Name}' (#{node.Id}) links back into itself; the code graph has a cycle and cannot be emitted"
            );
        }

        try
        {
            var builder = new StringBuilder();
            EmitStatements(node, level, builder);
            EmitBlocks(node, level, builder);
            EmitStateChanges(node, level, builder);
            EmitDialogChange(node, level, builder);
            EmitDialogAnswers(node, level, builder);
            return builder.ToString();
        }
        finally
        {
            walking.Remove(node.Id);
        }
    }

    /// <summary>Prepends <paramref name="level"/> to every line, blank lines included.</summary>
    private static string Prefix(string text, string level) =>
        string.Join("\r\n", text.Split("\r\n").Select(line => level + line)) + "\r\n";

    /// <summary>
    /// The two readers store <c>Code</c> in different shapes and both reach here: <c>.rson</c> as one
    /// array element per line, <c>.svr</c> as a single string with the breaks already embedded.
    /// <see cref="SvrReader"/>'s remarks require any consumer of both readers to handle both, and the
    /// compiler is one — accepting only the array form compiled every <c>.svr</c>-imported node to
    /// empty code, with no diagnostic to say so.
    /// </summary>
    private static string JoinCode(ScriptObject node)
    {
        if (!node.Payload.TryGetValue("Code", out var code))
            return string.Empty;

        return code.ValueKind switch
        {
            JsonValueKind.Array => string.Join("\r\n", code.EnumerateArray().Select(line => line.GetString() ?? string.Empty)),
            JsonValueKind.String => code.GetString() ?? string.Empty,
            _ => string.Empty,
        };
    }

    private static string StatementText(ScriptObject node)
    {
        var text = JoinCode(node);
        var trimmed = text.TrimEnd();

        // The 2004 compiler terminates unconditionally; the shipped binaries carry no ";;" and no
        // "};", so an already-terminated statement is left alone.
        return trimmed.EndsWith(';') || trimmed.EndsWith('}') ? text : text + ";";
    }

    private static string Condition(ScriptObject node) => JoinCode(node);

    private static string TextField(IReadOnlyDictionary<string, JsonElement> payload, string key) =>
        payload.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int IntField(IReadOnlyDictionary<string, JsonElement> payload, string key) =>
        payload.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : 0;

    private static string EtherCall(ScriptObject node)
    {
        var builder = new StringBuilder();
        builder
            .Append("Ether(")
            .Append(IntField(node.Payload, "Ether.Type"))
            .Append(",'")
            .Append(TextField(node.Payload, "Unique"))
            .Append("',\"")
            .Append(ToCodeText(TextField(node.Payload, "Msg")))
            .Append('"');

        foreach (var key in new[] { "Ship1", "Ship2", "Ship3" })
        {
            // Ship fields are expressions, not literals, so they are spliced raw and never quoted.
            var ship = TextField(node.Payload, key);
            if (ship.Trim().Length != 0)
            {
                builder.Append(',').Append(ship);
            }
        }

        return builder.Append(");").ToString();
    }

    private static List<ScriptObject> Sorted(IEnumerable<ScriptObject> nodes)
    {
        var list = nodes.ToList();
        ScriptCompileContext.SortByPosition(list);
        return list;
    }

    /// <summary>
    /// A block whose condition is the bare text <c>1</c> is emitted as its body alone, at the
    /// parent's level. That is what RScript 4.15f does, and what every shipped binary with such a
    /// block shows: none carries an <c>if(1)</c>. Only the exact spelling folds — <c>1 </c>,
    /// <c>(1)</c>, <c>true</c> and <c>2</c> all keep their wrapper in 4.15f's output.
    /// </summary>
    private string Block(ScriptObject node, string level, string keyword)
    {
        string condition = Condition(node);
        if (keyword == "if" && condition == "1")
            return EmitChildren(node, level);
        return level + keyword + "(" + condition + ") {\r\n" + EmitChildren(node, level + Indent) + level + "}\r\n";
    }

    private int RequireIndex(int index, ScriptObject target)
    {
        if (index < 0)
        {
            throw new ResFormatException(
                "scr",
                0,
                $"Link target #{target.Id} ({target.Type} '{target.Name}') is not in the compiled object list"
            );
        }

        return index;
    }

    /// <summary>Statements do not open a scope, so a statement's successors stay at its own level.
    /// Only <see cref="Block"/> indents. The 2004 reference indents here too, but every span it
    /// produced is a level deeper than the shipped files: across the 118 source/binary pairs,
    /// keeping the level flat takes DialogCode mismatches from 233 to 49 and DialogAnswerCode from
    /// 490 to 156, and is what makes the committed fixtures reproduce byte for byte.</summary>
    private void EmitStatements(ScriptObject node, string level, StringBuilder builder)
    {
        foreach (var target in Sorted(context.OutgoingTargets(node, "Top").Concat(context.OutgoingTargets(node, "TEther"))))
        {
            builder.Append(target.Type == "TEther" ? level + EtherCall(target) + "\r\n" : Prefix(StatementText(target), level));
            builder.Append(EmitChildren(target, level));
        }
    }

    private void EmitBlocks(ScriptObject node, string level, StringBuilder builder)
    {
        // One shared list: the 2004 source predates Twhile and the corpus never links one as a
        // child, so no evidence separates the two into their own passes.
        foreach (var target in Sorted(context.OutgoingTargets(node, "Tif").Concat(context.OutgoingTargets(node, "Twhile"))))
        {
            builder.Append(Block(target, level, target.Type == "Twhile" ? "while" : "if"));
        }
    }

    private void EmitStateChanges(ScriptObject node, string level, StringBuilder builder)
    {
        var targets = context.OutgoingTargets(node, "TState");
        if (targets.Count == 0)
        {
            return;
        }

        if (node.Type != "TState")
        {
            // Only the first transition survives: a plain code node carries no per-link condition to
            // branch on, so the reference compiler drops the rest (Form_Build.pas:283-305).
            var sorted = Sorted(targets);
            var first = sorted[0];

            // Reported from the place that actually drops them. The editor could compute this from
            // the model, but then two implementations would have to agree about WHICH link survives,
            // and this one is position-sorted while the dialog branch below is id-ordered.
            if (sorted.Count > 1)
            {
                Report(
                    Where(node)
                        + $": {sorted.Count} outgoing state transitions, but a non-state source emits only the first — keeping '{first.Name}', dropping "
                        + string.Join(", ", sorted.Skip(1).Select(t => $"'{t.Name}'"))
                );
            }
            builder
                .Append(level)
                .Append("ChangeState(")
                .Append(RequireIndex(context.IndexOfState(first), first))
                .Append(");\r\n")
                .Append(level)
                .Append("exit;\r\n");
            return;
        }

        foreach (var target in targets.OrderBy(t => IntField(LinkPayload(node, t), "Priority")))
        {
            builder
                .Append(level)
                .Append("if(")
                .Append(TextField(LinkPayload(node, target), "Expr"))
                .Append(") {\r\n")
                .Append(level)
                .Append(Indent)
                .Append("ChangeState(")
                .Append(RequireIndex(context.IndexOfState(target), target))
                .Append(");\r\n")
                .Append(level)
                .Append(Indent)
                .Append("exit;\r\n")
                .Append(level)
                .Append("}\r\n");
        }
    }

    private IReadOnlyDictionary<string, JsonElement> LinkPayload(ScriptObject source, ScriptObject target) =>
        context.FindOutgoingLink(source, target)?.Payload ?? NoPayload;

    private void EmitDialogChange(ScriptObject node, string level, StringBuilder builder)
    {
        var targets = context.OutgoingTargets(node, "TDialogMsg");
        if (targets.Count == 0)
        {
            return;
        }

        var first = targets[0];

        // Object-id order, not position order: OutgoingTargets filters the id-ordered ByType list, so
        // targets[0] is the lowest-numbered message. That is the reference's behaviour and not the
        // same rule the state branch above uses, which is why each branch words its own message.
        if (targets.Count > 1)
        {
            Report(
                Where(node)
                    + $": {targets.Count} outgoing dialog changes, but only the first is emitted — keeping #{first.Id}, dropping "
                    + string.Join(", ", targets.Skip(1).Select(t => $"#{t.Id}"))
            );
        }

        builder
            .Append(level)
            .Append("DChange(")
            .Append(RequireIndex(context.IndexOfDialogMessage(first), first))
            .Append(");\r\n")
            .Append(level)
            .Append("exit;\r\n");
    }

    private void EmitDialogAnswers(ScriptObject node, string level, StringBuilder builder)
    {
        foreach (var target in context.OutgoingTargets(node, "TDialogAnswer"))
        {
            builder
                .Append(level)
                .Append("DAdd(")
                .Append(RequireIndex(context.IndexOfDialogAnswer(target), target))
                .Append(");\r\n");
        }
    }
}
