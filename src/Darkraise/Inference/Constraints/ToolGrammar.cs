using System.Text;
using System.Text.Json;

namespace Darkraise.Inference.Constraints;

/// <summary>How a model writes that it calls a tool.</summary>
internal enum ToolCallForm
{
    /// <summary>A JSON object between the tokens <see cref="ToolGrammar.Start"/> and <see cref="ToolGrammar.End"/>.</summary>
    TaggedJson,

    /// <summary>An answer that is a JSON object and nothing else.</summary>
    BareJson,

    /// <summary>The same, as the engine itself asks for it.</summary>
    Prompted,

    /// <summary>The name and each argument in tags of their own, between the same tokens as <see cref="TaggedJson"/>.</summary>
    TaggedParameters,
}

/// <summary>A tool whose calls are held to a schema.</summary>
/// <param name="Name">ASCII letters, digits, underscores and hyphens.</param>
/// <param name="Schema">
/// The JSON Schema of the arguments, of the type <c>object</c>. No object in it has two members of one name.
/// </param>
/// <param name="IsStrict">Whether the arguments must fit the schema; else what cannot be held to it may be any object.</param>
internal sealed record ToolSchema(string Name, JsonElement Schema, bool IsStrict);

/// <summary>A call that the model wrote.</summary>
/// <param name="Name">The tool.</param>
/// <param name="Arguments">A JSON object, as the model wrote it.</param>
internal sealed record ToolCall(string Name, string Arguments);

/// <summary>What one call of some tools can look like. Thread-safe; it remembers what it allows, as its constraints do.</summary>
internal sealed class ToolGrammar
{
    /// <summary>The token before a call in a form with marks.</summary>
    internal const string Start = "<tool_call>";

    /// <summary>The token behind a call in a form with marks.</summary>
    internal const string End = "</tool_call>";

    // Of the form that reads each argument by its schema; empty for the others.
    private readonly Dictionary<string, TaggedTool> _tagged = new(StringComparer.Ordinal);

    private ToolGrammar(ToolCallForm form, Grammar call, IReadOnlyList<string> loose)
    {
        Form = form;
        Call = new OutputConstraint(call);
        Loose = loose;
    }

    internal ToolCallForm Form { get; }

    internal bool HasMarks => HasMarksIn(Form);

    /// <summary>One call as a whole, without the marks.</summary>
    internal OutputConstraint Call { get; }

    /// <summary>
    /// Any text that begins as a call does. It is complete from the place on at which the text is one. Null for a form with marks.
    /// </summary>
    internal OutputConstraint? Opening =>
        Form switch
        {
            ToolCallForm.BareJson => BareOpening,
            ToolCallForm.Prompted => PromptedOpening,
            _ => null,
        };

    /// <summary>What the calls of tools that are not strict cannot be held to, each with the tool and the place in its schema.</summary>
    internal IReadOnlyList<string> Loose { get; }

    private static OutputConstraint BareOpening { get; } = new(CreateOpening(ToolCallForm.BareJson));

    private static OutputConstraint PromptedOpening { get; } = new(CreateOpening(ToolCallForm.Prompted));

    internal static bool HasMarksIn(ToolCallForm form) => form is ToolCallForm.TaggedJson or ToolCallForm.TaggedParameters;

    /// <param name="form">How the model writes calls.</param>
    /// <param name="tools">The tools that can be called, at least one.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <exception cref="ArgumentException">
    /// A strict tool has a schema that is not supported, a name of a parameter cannot be written in the form, or the grammar becomes
    /// too large.
    /// </exception>
    internal static ToolGrammar Create(
        ToolCallForm form,
        IReadOnlyList<ToolSchema> tools,
        CancellationToken cancellationToken = default
    )
    {
        if (form == ToolCallForm.TaggedParameters)
            return CreateTagged(tools, cancellationToken);
        JsonRules rules = new();
        List<string> loose = [];
        GrammarElement space = SpaceOf(form, rules);
        int names = rules.AddRule();
        foreach (ToolSchema tool in tools)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rules.Tool = tool.Name;
            int arguments = WriteArguments(tool, rules, loose);
            rules.Add(
                names,
                [
                    .. JsonRules.Literal($"{tool.Name}\""),
                    space,
                    .. JsonRules.Literal(","),
                    space,
                    .. JsonRules.Literal($"\"{ArgumentsIn(form)}\""),
                    space,
                    .. JsonRules.Literal(":"),
                    space,
                    JsonRules.Of(arguments),
                    space,
                ]
            );
        }

        int call = rules.Enclosed([
            .. WriteHead(form, rules, space),
            space,
            .. JsonRules.Literal("\""),
            JsonRules.Of(names),
            .. JsonRules.Literal("}"),
        ]);
        if (form == ToolCallForm.Prompted)
        {
            int bare = call;
            call = rules.AddRule();
            rules.Add(call, JsonRules.Of(bare));
            rules.Add(
                call,
                JsonRules.Of(rules.Enclosed([.. WriteWrapper(space), JsonRules.Of(bare), space, .. JsonRules.Literal("}")]))
            );
        }

        int root = rules.AddRule();
        rules.Add(
            root,
            HasMarksIn(form)
                ? [.. JsonRules.Literal("\n"), JsonRules.Of(call), .. JsonRules.Literal("\n")]
                : [.. WriteLead(form, rules, space), JsonRules.Of(call)]
        );
        return new ToolGrammar(form, rules.Build(root), loose);
    }

    /// <summary>Reads a call that the grammar held.</summary>
    /// <param name="call">All that the model wrote of it, without the marks.</param>
    internal ToolCall Read(ReadOnlySpan<byte> call)
    {
        if (Form == ToolCallForm.TaggedParameters)
        {
            string name = TaggedTool.ReadName(ref call);
            return new ToolCall(name, _tagged[name].Read(call));
        }

        JsonElement json = JsonElement.Parse(call[call.IndexOf((byte)'{')..]);
        if (json.TryGetProperty("function", out JsonElement wrapped))
            json = wrapped;
        return new ToolCall(json.GetProperty("name").GetString()!, json.GetProperty(ArgumentsIn(Form)).GetRawText());
    }

    private static ToolGrammar CreateTagged(IReadOnlyList<ToolSchema> tools, CancellationToken cancellationToken)
    {
        JsonRules rules = new();
        List<string> loose = [];
        TaggedTool[] tagged = new TaggedTool[tools.Count];
        int names = rules.AddRule();
        for (int i = 0; i < tagged.Length; i++)
        {
            rules.Tool = tools[i].Name;
            tagged[i] = new TaggedTool(tools[i], rules, loose, cancellationToken);
            rules.Add(names, [.. JsonRules.Literal(TaggedTool.NameOf(tools[i])), JsonRules.Of(tagged[i].Parameters)]);
        }

        ToolGrammar grammar = new(ToolCallForm.TaggedParameters, rules.Build(TaggedTool.WriteCall(rules, names)), loose);
        for (int i = 0; i < tagged.Length; i++)
            grammar._tagged.Add(tools[i].Name, tagged[i]);
        return grammar;
    }

    private static string ArgumentsIn(ToolCallForm form) => HasMarksIn(form) ? "arguments" : "parameters";

    // What has no mark is recognized by its beginning, so it may have more forms. Behind a mark white space only costs tokens.
    private static GrammarElement SpaceOf(ToolCallForm form, JsonRules rules) =>
        JsonRules.Of(HasMarksIn(form) ? rules.Space : rules.LooseSpace);

    private static int WriteArguments(ToolSchema tool, JsonRules rules, List<string> loose)
    {
        try
        {
            // Alone first, because what was added to the rules of the others cannot be taken back. The call is a level itself.
            JsonSchemaGrammar.Create(tool.Schema, Grammar.MaxLevels - 1);
        }
        catch (ArgumentException e) when (!tool.IsStrict)
        {
            loose.Add($"The arguments of the tool '{tool.Name}' are not held to its schema. {e.Message}");
            return rules.AnyObject;
        }
        catch (ArgumentException e)
        {
            throw new ArgumentException($"The tool '{tool.Name}' is strict. {e.Message}", e);
        }

        return JsonSchemaGrammar.Write(tool.Schema, rules);
    }

    /// <summary>What may stand before the object: white space, and for a model that was asked in words the line that opens a fence.</summary>
    private static GrammarElement[] WriteLead(ToolCallForm form, JsonRules rules, GrammarElement space)
    {
        if (form != ToolCallForm.Prompted)
            return [space];
        int fence = rules.AddRule();
        rules.Add(fence);
        foreach (string name in new[] { "", "json", "tool_code" })
            rules.Add(fence, [.. JsonRules.Literal($"```{name}\n"), space]);
        return [space, JsonRules.Of(fence)];
    }

    /// <summary>The object up to the sign before the name of the tool.</summary>
    private static GrammarElement[] WriteHead(ToolCallForm form, JsonRules rules, GrammarElement space)
    {
        int type = rules.AddRule();
        rules.Add(type);
        // Some models write the member that the tools have in the prompt.
        if (form == ToolCallForm.BareJson)
            rules.Add(type, WriteType(space));
        return
        [
            .. JsonRules.Literal("{"),
            space,
            JsonRules.Of(type),
            .. JsonRules.Literal("\"name\""),
            space,
            .. JsonRules.Literal(":"),
        ];
    }

    /// <summary>
    /// What stands before the object in a wrapper that is no part of what the engine asks for: models know it from the lists of tools
    /// of other programs.
    /// </summary>
    private static GrammarElement[] WriteWrapper(GrammarElement space) =>
        [
            .. JsonRules.Literal("{"),
            space,
            .. WriteType(space),
            .. JsonRules.Literal("\"function\""),
            space,
            .. JsonRules.Literal(":"),
            space,
        ];

    private static GrammarElement[] WriteType(GrammarElement space) =>
        [
            .. JsonRules.Literal("\"type\""),
            space,
            .. JsonRules.Literal(":"),
            space,
            .. JsonRules.Literal("\"function\""),
            space,
            .. JsonRules.Literal(","),
            space,
        ];

    private static Grammar CreateOpening(ToolCallForm form)
    {
        JsonRules rules = new();
        GrammarElement space = SpaceOf(form, rules);
        int rest = rules.AddRule();
        rules.Add(rest);
        rules.Add(rest, GrammarElement.OneOf(ByteSet.Between(0, 255)), JsonRules.Of(rest));
        int root = rules.AddRule();
        GrammarElement[] lead = WriteLead(form, rules, space),
            end = [.. WriteHead(form, rules, space), JsonRules.Of(rest)];
        rules.Add(root, [.. lead, .. end]);
        if (form == ToolCallForm.Prompted)
            rules.Add(root, [.. lead, .. WriteWrapper(space), .. end]);
        return rules.Build(root);
    }
}
