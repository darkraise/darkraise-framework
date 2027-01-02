using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Files;
using Darkraise.Inference.Templates;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>Writes conversations as a model was trained to read them. Several threads can use it.</summary>
/// <param name="template">The template.</param>
/// <param name="specialTokens">The special tokens that it can name, such as <c>bos_token</c>.</param>
/// <param name="clock">The clock that it reads.</param>
internal sealed class ConversationWriter(
    ChatTemplate template,
    IReadOnlyDictionary<string, string> specialTokens,
    TimeProvider clock
)
{
    private const string TemplateFile = "chat_template.jinja";

    // What a model without a form of its own reads around the tools, before its first question. Small models are sensitive to each
    // phrase: where a reply "in plain text" is asked for they begin it with these words, and tools in the wrapper that other templates
    // write around them make them wrap their calls too. So a change has to be tried with a model.
    private const string ToolIntroduction = "These functions can help you:\n";
    private const string ToolPrompt = """

        To call one, reply only with this JSON and nothing else:
        {"name": <function name>, "parameters": <object with the arguments>}
        Call one when the message below asks for what it does. Any other message needs no function: reply to it as a helpful assistant, from your own knowledge.

        The message:

        """;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // The names of templates, and those of the notes of a GGUF file.
    private static readonly (string Name, string Note)[] SpecialTokens =
    [
        ("bos_token", "bos_token_id"),
        ("eos_token", "eos_token_id"),
        ("unk_token", "unknown_token_id"),
        ("pad_token", "padding_token_id"),
    ];

    /// <summary>Whether the template asks if the model is to think.</summary>
    internal bool HasThinkingSwitch => template.HasThinkingSwitch;

    /// <summary>
    /// How the model writes calls of tools; null when its template has a form that is not supported. Models that are made from
    /// another one keep its template and change the name, so the template tells it.
    /// </summary>
    internal ToolCallForm? ToolForm { get; } = FindToolForm(template);

    /// <summary>Finds the template that the files of a model hold; null when they have none.</summary>
    /// <exception cref="FileFormatException">A file is damaged or over the limit.</exception>
    internal static string? FindTemplate(ModelFolder folder)
    {
        if (folder.Weights is GgufContainer gguf)
            return gguf.Metadata.Text("tokenizer.chat_template");
        if (folder.ReadFile(TemplateFile) is { } file)
        {
            try
            {
                return StrictUtf8.GetString(file).TrimStart('\uFEFF');
            }
            catch (DecoderFallbackException e)
            {
                throw new MalformedFileException($"The {TemplateFile} of the model is no UTF-8 text.", e);
            }
        }

        string? text = null;
        ModelJson.Read(folder, ModelJson.TokenizerFile, root =>
        {
            if (root.TryGetProperty("chat_template", out JsonElement template))
                text = ReadTemplate(template);
        });
        return text;
    }

    /// <summary>Reads the special tokens of a model and a template.</summary>
    /// <exception cref="FileFormatException">A file is damaged, or the template is broken or uses what is not supported.</exception>
    internal static ConversationWriter Create(
        string template,
        ModelFolder folder,
        TextTokenizer tokenizer,
        InferenceLimits limits,
        TimeProvider clock,
        CancellationToken cancellationToken
    )
    {
        Dictionary<string, string> special = new(StringComparer.Ordinal);
        if (folder.Weights is GgufContainer gguf)
        {
            Dictionary<int, string> texts = tokenizer.SpecialTokens.ToDictionary(token => token.Value, token => token.Key);
            foreach ((string name, string note) in SpecialTokens)
            {
                if (
                    gguf.Metadata.Number("tokenizer.ggml." + note) is >= 0 and <= int.MaxValue and var number
                    && texts.TryGetValue((int)number, out string? text)
                )
                    special.Add(name, text);
            }
        }
        else
        {
            ModelJson.Read(folder, ModelJson.TokenizerFile, root =>
            {
                foreach ((string name, _) in SpecialTokens)
                {
                    if (ModelJson.SpecialToken(root, name) is { } text)
                        special.Add(name, text);
                }
            });
        }

        return new ConversationWriter(ChatTemplate.Parse(template, limits, cancellationToken), special, clock);
    }

    /// <summary>Writes a conversation up to the place where the model answers.</summary>
    /// <param name="messages">The messages.</param>
    /// <param name="tools">The tools that the model reads of.</param>
    /// <param name="thinking">Whether the model thinks first; null leaves it to the template.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal TemplatePrompt Write(
        IReadOnlyList<TemplateMessage> messages,
        IReadOnlyList<TemplateTool> tools,
        bool? thinking,
        CancellationToken cancellationToken
    ) => Write(messages, tools, thinking, beginsAnswer: true, cancellationToken);

    /// <summary>Finds where the template lets the model begin its answer.</summary>
    /// <param name="prompt">What the other arguments gave up to the place where the model answers.</param>
    /// <param name="messages">The messages.</param>
    /// <param name="tools">The tools that the model reads of.</param>
    /// <param name="thinking">Whether the model thinks first; null leaves it to the template.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>The length of what the prompt has in common with the conversation alone.</returns>
    internal int FindAnswerStart(
        TemplatePrompt prompt,
        IReadOnlyList<TemplateMessage> messages,
        IReadOnlyList<TemplateTool> tools,
        bool? thinking,
        CancellationToken cancellationToken
    ) => prompt.Text.AsSpan().CommonPrefixLength(Write(messages, tools, thinking, beginsAnswer: false, cancellationToken).Text);

    private TemplatePrompt Write(
        IReadOnlyList<TemplateMessage> messages,
        IReadOnlyList<TemplateTool> tools,
        bool? thinking,
        bool beginsAnswer,
        CancellationToken cancellationToken
    )
    {
        if (ToolForm == ToolCallForm.Prompted)
        {
            try
            {
                messages = WriteTools(messages, tools, new TemplateContext(new TemplateBudget(cancellationToken), clock));
                tools = [];
            }
            catch (TemplateFailure failure)
            {
                return new TemplatePrompt { Error = $"The tools cannot be written: {failure.Message}." };
            }
        }

        return template.Render(
            new TemplateInput(messages)
            {
                Tools = tools,
                SpecialTokens = specialTokens,
                Thinking = thinking,
                BeginsAnswer = beginsAnswer,
                TimeProvider = clock,
            },
            cancellationToken
        );
    }

    private static ToolCallForm? FindToolForm(ChatTemplate template)
    {
        if (!template.ReadsTools)
            return ToolCallForm.Prompted;
        bool hasMark = Has(ToolGrammar.Start);
        if (hasMark && Has("<function=") && Has("<parameter="))
            return ToolCallForm.TaggedParameters;
        if (hasMark && Has("arguments") && !Has("<tool_calls>"))
            return ToolCallForm.TaggedJson;
        return Has("ipython") && Has("\"parameters\": ") ? ToolCallForm.BareJson : null;

        bool Has(string text) => template.Source.Contains(text, StringComparison.Ordinal);
    }

    /// <summary>Writes the tools, their calls and the results as texts, for a template that knows none of them.</summary>
    private static List<TemplateMessage> WriteTools(
        IReadOnlyList<TemplateMessage> messages,
        IReadOnlyList<TemplateTool> tools,
        TemplateContext context
    )
    {
        List<TemplateMessage> written = [];
        bool isBehindResult = false;
        foreach (TemplateMessage message in messages)
        {
            if (message.Answered is { } call)
            {
                MapValue result = new();
                result.Set(MarkedText.FromTemplate("function"), MarkedText.FromTemplate(call.Name));
                result.Set(MarkedText.FromTemplate("result"), MarkedText.FromTemplate(message.Content));
                string line = TemplateJson.Write(context, result);
                // The results of one answer are one message, because such templates want the roles in turn.
                if (isBehindResult)
                    written[^1] = written[^1] with { Content = $"{written[^1].Content}\n{line}" };
                else
                    written.Add(new TemplateMessage("user", line));
                isBehindResult = true;
                continue;
            }

            isBehindResult = false;
            string[] parts =
            [
                .. message.Content.Length > 0 || message.Calls.Count == 0 ? [message.Content] : Array.Empty<string>(),
                .. message.Calls.Select(made => WriteCall(made, context)),
            ];
            written.Add(message with { Content = string.Join('\n', parts), Calls = [] });
        }

        int first = written.FindIndex(message => message.Role == "user");
        if (tools.Count > 0 && first >= 0)
        {
            string lines = string.Concat(tools.Select(tool => WriteTool(tool, context) + "\n"));
            written[first] = written[first] with { Content = $"{ToolIntroduction}{lines}{ToolPrompt}{written[first].Content}" };
        }

        return written;
    }

    private static string WriteTool(TemplateTool tool, TemplateContext context)
    {
        MapValue value = new();
        value.Set(MarkedText.FromTemplate("name"), MarkedText.FromTemplate(tool.Name));
        value.Set(MarkedText.FromTemplate("description"), MarkedText.FromTemplate(tool.Description));
        value.Set(MarkedText.FromTemplate("parameters"), TemplateValues.FromJson(tool.Parameters));
        return TemplateJson.Write(context, value);
    }

    private static string WriteCall(TemplateCall call, TemplateContext context)
    {
        MapValue value = new();
        value.Set(MarkedText.FromTemplate("name"), MarkedText.FromTemplate(call.Name));
        value.Set(MarkedText.FromTemplate("parameters"), TemplateValues.FromJson(call.Arguments));
        return TemplateJson.Write(context, value);
    }

    // A model can have several templates, of which the one named default is for conversations.
    private static string? ReadTemplate(JsonElement template)
    {
        if (template.ValueKind == JsonValueKind.String)
            return template.GetString();
        if (template.ValueKind != JsonValueKind.Array)
            return null;
        foreach (JsonElement one in template.EnumerateArray())
        {
            if (
                one.ValueKind == JsonValueKind.Object
                && one.TryGetProperty("name", out JsonElement name)
                && name.ValueKind == JsonValueKind.String
                && name.ValueEquals("default")
                && one.TryGetProperty("template", out JsonElement text)
                && text.ValueKind == JsonValueKind.String
            )
                return text.GetString();
        }

        return null;
    }
}
