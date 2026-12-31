using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Llm;

namespace Darkraise.Translation;

/// <summary>Translates with a chat model.</summary>
/// <remarks>
/// Every failure of the model is in <see cref="TranslationResult.Error"/>. It can be used by several threads, so a caller translates many
/// texts in parallel.
/// </remarks>
public sealed class ChatTranslator : ITranslator
{
    private readonly IChatClient _client;
    private readonly string _instructions;
    private readonly GlossaryTerm[] _glossary;
    private readonly Regex? _protectedText;
    private readonly Func<TranslationInput, IReadOnlyList<GlossaryTerm>, string>? _prompt;
    private readonly ChatOptions _chat;

    /// <summary>A translator over a client, which it does not dispose.</summary>
    /// <param name="client">The client.</param>
    /// <param name="options">The settings; null for the defaults.</param>
    /// <exception cref="ArgumentException">
    /// A term of the glossary has an empty source or stem, or the chat options hold instructions, tools or an output format.
    /// </exception>
    public ChatTranslator(IChatClient client, ChatTranslatorOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        options ??= new ChatTranslatorOptions();
        if (options.Glossary.Any(term => string.IsNullOrWhiteSpace(term.Source) || term.Stem?.Trim() is ""))
            throw new ArgumentException("A term of the glossary has an empty source or stem.", nameof(options));
        if (options.Chat.System is not null)
            throw new ArgumentException(
                "The chat options hold a system text. What the model should know belongs into the translator's instructions.",
                nameof(options)
            );
        if (options.Chat.Tools.Count > 0 || options.Chat.OutputFormat is not null)
            throw new ArgumentException(
                "The chat options hold tools or an output format, and a translation is plain text.",
                nameof(options)
            );

        _client = client;
        _instructions = options.Instructions;
        _glossary = [.. options.Glossary];
        _protectedText = options.ProtectedText;
        _prompt = options.Prompt;
        _chat = options.Chat;
    }

    /// <inheritdoc/>
    public ILanguageCodeMapper LanguageCodeMapper { get; } = new IsoLanguageCodeMapper();

    /// <inheritdoc/>
    public async Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input.SourceText))
            return Translated(input, input.SourceText);

        try
        {
            return await AskAsync(input, cancellationToken).ConfigureAwait(false);
        }
        catch (RegexMatchTimeoutException exception)
        {
            return Failed(input, exception.Message);
        }
    }

    private async Task<TranslationResult> AskAsync(TranslationInput input, CancellationToken cancellationToken)
    {
        var protectedParts = FindProtectedParts(input.SourceText);
        var terms = Array.FindAll(_glossary, term =>
            input.SourceText.Contains(term.Stem ?? term.Source, StringComparison.OrdinalIgnoreCase)
        );
        var options = _prompt is null ? _chat with { System = WriteInstructions(input) } : _chat;
        IReadOnlyList<ChatMessage> messages =
        [
            ChatMessage.User(_prompt is null ? WriteMessage(input.SourceText, terms) : _prompt(input, terms)),
        ];

        for (var isRepeat = false; ; isRepeat = true)
        {
            var response = await _client
                .CompleteAsync(new ChatRequest { Messages = messages, Options = options }, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessful)
                return Failed(input, response.Error.Message);
            if (response.FinishReason == ChatFinishReason.Length)
                return Failed(input, "The translation was cut off at the token limit or at the end of the model's context.");
            if (response.ToolCalls.Count > 0)
                return Failed(input, "The model called a tool instead of translating.");
            if (string.IsNullOrWhiteSpace(response.Text))
                return Failed(input, "The model gave an empty answer.");

            var translation = WithOuterWhiteSpaceOf(input.SourceText, response.Text);
            var translatedParts = FindProtectedParts(translation);
            var missing = Without(protectedParts, translatedParts);
            var additional = Without(translatedParts, protectedParts);
            if (missing.Count == 0 && additional.Count == 0)
                return Translated(input, translation);

            var difference = Describe(missing, additional);
            if (isRepeat)
                return Failed(input, $"The translation did not keep the tags and placeholders of the text. {difference}");
            messages =
            [
                .. messages,
                response.Message,
                ChatMessage.User(
                    $"Every tag and placeholder has to stay exactly as it is. {difference} Answer again with the whole translation alone."
                ),
            ];
        }
    }

    private string WriteInstructions(TranslationInput input)
    {
        var text = new StringBuilder(
            $"Translate the user's text from {input.SourceLanguage} to {input.TargetLanguage}. Answer with the translation alone."
        );
        if (!string.IsNullOrWhiteSpace(_instructions))
            text.Append('\n').Append(_instructions);
        if (_protectedText is not null)
            text.Append("\nKeep every tag and placeholder exactly as it is.");
        return text.ToString();
    }

    private static string WriteMessage(string sourceText, GlossaryTerm[] terms)
    {
        if (terms.Length == 0)
            return sourceText;

        var text = new StringBuilder("Use these translations and do not repeat them:\n");
        foreach (var term in terms)
            text.Append(term.Source).Append(" = ").Append(term.Target).Append('\n');
        return text.Append("\nText:\n").Append(sourceText).ToString();
    }

    private static string WithOuterWhiteSpaceOf(string sourceText, string answer)
    {
        var start = sourceText.AsSpan(0, sourceText.Length - sourceText.AsSpan().TrimStart().Length);
        var end = sourceText.AsSpan(sourceText.AsSpan().TrimEnd().Length);
        return string.Concat(start, answer.AsSpan().Trim(), end);
    }

    // A pattern that can match nothing does so once for each character, which says how long a text is and not what it keeps.
    private List<string> FindProtectedParts(string text) =>
        _protectedText is null
            ? []
            : [.. _protectedText.Matches(text).Select(match => match.Value).Where(part => part.Length > 0)];

    private static List<string> Without(List<string> parts, List<string> others)
    {
        var counts = others.CountBy(part => part, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var rest = new List<string>();
        foreach (var part in parts)
        {
            if (counts.GetValueOrDefault(part) is > 0 and var count)
                counts[part] = count - 1;
            else
                rest.Add(part);
        }
        return rest;
    }

    private static string Describe(List<string> missing, List<string> additional)
    {
        var sentences = new List<string>();
        if (missing.Count > 0)
            sentences.Add($"Missing: {string.Join(", ", missing)}.");
        if (additional.Count > 0)
            sentences.Add($"Not in the text: {string.Join(", ", additional)}.");
        return string.Join(' ', sentences);
    }

    private static TranslationResult Translated(TranslationInput input, string text) =>
        new(input.SourceLanguage, input.TargetLanguage, input.SourceText, text);

    private static TranslationResult Failed(TranslationInput input, string error) =>
        new(input.SourceLanguage, input.TargetLanguage, input.SourceText, targetText: null, error);
}
