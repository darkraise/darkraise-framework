using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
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
    /// <param name="thinking">Whether the model thinks first; null leaves it to the template.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal TemplatePrompt Write(IReadOnlyList<TemplateMessage> messages, bool? thinking, CancellationToken cancellationToken) =>
        template.Render(
            new TemplateInput(messages)
            {
                SpecialTokens = specialTokens,
                Thinking = thinking,
                TimeProvider = clock,
            },
            cancellationToken
        );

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
