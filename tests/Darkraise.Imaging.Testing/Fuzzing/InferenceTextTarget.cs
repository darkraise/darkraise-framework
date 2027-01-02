using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Darkraise.Documents.Epub;
using Darkraise.Games.SpaceRanger.Translation;
using Darkraise.Inference;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Running;
using Darkraise.Inference.Templates;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Translation;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Constraints;
using Darkraise.Tests.Inference.NGrams;
using Darkraise.Tests.Inference.Tokenization;
using Darkraise.Translation;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>inference-text</c> target: a selector byte, then what a reader of texts gets. Where two texts belong together, a zero
/// byte stands between them, and the shorter one is first: the text for a tokenizer, a message for a template, the choices of a
/// model for a schema, a sentence for a file of n-grams, a game text for what a model makes of it, a message and the schema of a
/// tool for a template, the choices of a model that calls such a tool.
/// </summary>
/// <remarks>
/// A reader refuses a file with a <c>FileFormatException</c> or, for XHTML, an <c>EpubParseException</c>; every other exception
/// is a finding. So is a token outside of its text, a sign that steers the model out of a caller's text, a message that a
/// template is said to have written itself, an answer under a schema that is no JSON or cannot go on, an untouched document
/// with other bytes, an edit that changes anything else, a translation that lost or changed a tag or value of its text, and a call
/// that is read as another tool or as arguments that a strict tool does not allow.
/// </remarks>
public static class InferenceTextTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger input returns before the readers.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const long HeapCeiling = 1L << 30;

    // The forms of which a selector byte was first the remainder.
    private const int FirstForms = 9;

    // Longer ones only repeat what shorter ones do, and some of the work grows faster than its text.
    private const int LongestText = 4096;
    private const int LongestGameText = 1000;
    private const int LongestAnswer = 512;

    // In no template, so it came from a message wherever it is.
    private const char Mark = '\uE000';

    private const string Inserted = "1 < 2 & \"3\" ";

    private const string Tool = "look-up";

    private static readonly Dictionary<string, string> SpecialTokens = new() { ["bos_token"] = "<s>", ["eos_token"] = "</s>" };

    // Instrumented code must not run before the fuzzer is there, so nothing of the engine is made with the class.
    private static readonly Lazy<MarianTokenizer> Letters = new(CreateLetters);
    private static readonly Lazy<ToolSchema> OtherTool = new(() =>
        new("b", JsonElement.Parse("""{"type":"object","properties":{"a":{"type":"string"}}}"""), IsStrict: true)
    );

    /// <summary>
    /// What an input is. A new form goes to the end, and its number is its only selector: every other byte means what it did
    /// before, so that stored inputs keep their reader.
    /// </summary>
    internal enum Form
    {
        SentencePiece,
        TokenizerJson,
        BytePairFiles,
        WordPieceFile,
        Template,
        Schema,
        Arpa,
        Xhtml,
        Markers,
        ToolRequest,
        TaggedJsonCall,
        BareJsonCall,
        PromptedCall,
        TaggedParametersCall,
    }

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "inference-text",
            ["Darkraise.Inference", "Darkraise.Documents.Epub.EpubText", "Darkraise.Documents.Epub.EpubPassage"],
            [
                "src/Darkraise/Inference/Constraints",
                "src/Darkraise/Inference/NGrams",
                "src/Darkraise/Inference/Templates",
                "src/Darkraise/Inference/Tokenization",
                "src/Darkraise/Inference/Translation",
                "src/Darkraise/Inference/Files/ProtobufReader.cs",
                "src/Darkraise/Inference/ConversationWriter.cs",
                "src/Darkraise/Inference/InferenceLimits.cs",
                "src/Darkraise/Documents/Epub/EpubPassage.cs",
                "src/Darkraise/Documents/Epub/EpubTextEdit.cs",
                "src/Darkraise/Documents/Epub/EpubTextMap.cs",
                "src/Darkraise/Documents/Epub/EpubTextPart.cs",
                "src/Darkraise/Documents/Epub/EpubTextScanner.cs",
                "src/Darkraise/Documents/Epub/EpubTextWriter.cs",
                "src/Darkraise/Documents/Epub/Validation/XmlFile.cs",
                "src/Darkraise/Games/SpaceRanger/Translation/SpaceRangerText.cs",
                "src/Darkraise/Llm/JsonText.cs",
                "src/Darkraise/Text/Unicode",
                "tests/Darkraise.Imaging.Testing/Fuzzing/InferenceTextTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/InferenceInput.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(InferenceInput.MaxRequest, 0, InferenceInput.BufferBudget, HeapCeiling),
            "inference-text.dict",
            false,
            Run,
            exception => exception is (FileFormatException and not CodecFaultException) or EpubParseException
        );

    /// <summary>The form that the first byte of an input picks.</summary>
    internal static Form FormOf(byte selector) =>
        (Form)(selector < Enum.GetValues<Form>().Length ? selector : selector % FirstForms);

    /// <summary>The seeds, by their names.</summary>
    internal static Dictionary<string, byte[]> Seeds()
    {
        const string text = "Hello  world<|im_start|> и й\n<think>12 \uE001a";
        Dictionary<string, byte[]> files = TokenizerFiles.VocabularyFiles();
        byte[] arguments = Utf8(
            """
            {"type":"object","properties":{"city":{"type":"string","description":"\uE000"},"note":{"type":["string","null"]},"days":{"type":"integer","minimum":1,"maximum":9},"kind":{"enum":["x","a b"]},"on":{"type":"string","format":"date"},"any":{},"list":{"type":"array","items":{"$ref":"#/$defs/n"}}},"required":["city","kind"],"$defs":{"n":{"type":"boolean"}}}
            """
        );
        return new()
        {
            ["sentencepiece"] = Seed(
                Form.SentencePiece,
                "xyx ab  aba",
                SentencePieceFile.Write(normalizer: SentencePieceFile.Bytes(2, SentencePieceFile.CharacterMap))
            ),
            ["tokenizer-byte-level"] = Seed(Form.TokenizerJson, text, TokenizerFiles.Write(TokenizerFiles.ByteLevel())),
            ["tokenizer-spaces"] = Seed(Form.TokenizerJson, "ab <s>b й", TokenizerFiles.Write(TokenizerFiles.SpaceBytePairs())),
            ["tokenizer-gemma"] = Seed(
                Form.TokenizerJson,
                "a b\n\n<table>  a\t<start_of_turn>",
                TokenizerFiles.Write(TokenizerFiles.GemmaPairs())
            ),
            ["tokenizer-unigram"] = Seed(Form.TokenizerJson, "ab  aba <mask>", TokenizerFiles.Write(TokenizerFiles.Unigram())),
            ["tokenizer-words"] = Seed(
                Form.TokenizerJson,
                "Playing, don't +и",
                TokenizerFiles.Write(TokenizerFiles.WordPieces())
            ),
            ["byte-pair-files"] = Seed(
                Form.BytePairFiles,
                text,
                InferenceInput.Join(files["vocab.json"], files["merges.txt"], files["tokenizer_config.json"])
            ),
            ["word-piece-file"] = Seed(Form.WordPieceFile, "playing, 中 [CLS]", Utf8(string.Join('\n', TokenizerFiles.Words))),
            ["template"] = Seed(
                Form.Template,
                " Hello \"you\" ",
                Utf8(
                    """
                    {%- macro line(role, text) %}{{ '<|' ~ role ~ '|>' + text | trim }}{% endmacro -%}
                    {% set ns = namespace(last=0) %}{% for m in messages -%}{% if m['content'] is string -%}
                    {% if loop.first and m.role != 'system' %}{{ bos_token }}{% elif loop.index0 > 9 %}{{ raise_exception('long') }}{% endif %}
                    {{ line(m.role, m.content[:20].split('"')[0].replace("e", "a")) }}{{ m | tojson }}{% endif %}{% set ns.last = loop.index0 %}
                    {%- endfor %}{{ strftime_now('%Y') if add_generation_prompt and not tools else '' }}
                    """
                )
            ),
            ["schema"] = Seed(
                Form.Schema,
                """{"name":"ab","kind":"x","at":"2027-01-01"}""",
                Utf8(
                    """
                    {"type":"object","properties":{"name":{"type":"string","minLength":1,"maxLength":5},"kind":{"enum":["x","y",1]},"at":{"type":"string","format":"date"},"list":{"type":"array","items":{"$ref":"#/$defs/n"},"minItems":1,"maxItems":3},"any":{"anyOf":[{"type":"null"},{"type":"number"}]}},"required":["name","kind"],"additionalProperties":{"type":"boolean"},"$defs":{"n":{"type":"integer","minimum":-5,"maximum":120}}}
                    """
                )
            ),
            ["arpa"] = Seed(Form.Arpa, "старый ship lands here", Utf8(ArpaFile.Write(ArpaFile.Reference))),
            ["xhtml"] =
            [
                (byte)Form.Xhtml,
                .. Utf8(
                    """
                    <?xml version="1.0" encoding="utf-8"?><!DOCTYPE html>
                    <html xmlns="http://www.w3.org/1999/xhtml" xml:lang="en"><head><title>T</title></head><body>
                    <h1>One &amp; two</h1><p>A <i>small</i> word&#160;here<br/>and<!-- no --> more.</p><ul><li>a<p lang="ru">б</p>c</li></ul>
                    <p><![CDATA[1 < 2]]> <img src="a.png"/>&nbsp;so&shy;on</p><pre>left  out</pre></body></html>
                    """
                ),
            ],
            ["markers"] = Seed(
                Form.Markers,
                "<clr>Hello</clr> [p1], take {[p1] + 2} or <Player><br>so. Yes 5!",
                Utf8("abc* *d* *e*\n*f\ngh*~\n!*")
            ),
            ["tool-request"] = Seed(
                Form.ToolRequest,
                "Hello \"you\"",
                InferenceInput.Join(
                    arguments,
                    Utf8(
                        """
                        {%- if tools %}<tools>{% for tool in tools %}{{ tool | tojson }}{% endfor %}</tools>{% endif %}
                        {%- for m in messages %}<|{{ m.role }}|>{% if m.reasoning_content %}<think>{{ m.reasoning_content }}</think>{% endif %}{{ m.content }}
                        {%- for call in m.tool_calls or [] %}<tool_call>{{ call.function.name }}{% for name, value in call.function.arguments | items %}<parameter={{ name }}>{{ value if value is string else value | tojson }}{% endfor %}{% endfor %}
                        {%- endfor %}{% if add_generation_prompt %}<|assistant|>{% endif %}
                        """
                    )
                )
            ),
            ["tool-request-prompted"] = Seed(
                Form.ToolRequest,
                "Hello",
                InferenceInput.Join(
                    arguments,
                    Utf8("{{ bos_token }}{% for m in messages %}<|{{ m.role }}|>{{ m.content | trim }}{% endfor %}")
                )
            ),
            ["call-tagged-json"] = Seed(
                Form.TaggedJsonCall,
                "\n{\"name\": \"look-up\", \"arguments\": {\"city\": \"a\", \"note\": null, \"kind\": \"a b\", \"list\": [true]}}\n",
                arguments
            ),
            ["call-bare-json"] = Seed(
                Form.BareJsonCall,
                """{"type": "function", "name": "b", "parameters": {"a": "c"}}""",
                arguments
            ),
            ["call-prompted"] = Seed(
                Form.PromptedCall,
                """
                ```json
                {"type": "function", "function": {"name": "b", "parameters": {"a": "c"}}}
                """,
                arguments
            ),
            ["call-tagged-parameters"] = Seed(
                Form.TaggedParametersCall,
                """

                <function=look-up>
                <parameter=city>
                a
                b
                </parameter>
                <parameter=note>
                None
                </parameter>
                <parameter=kind>
                a b
                </parameter>
                <parameter=any>
                {"a": [1, True]}
                </parameter>
                </function>

                """,
                arguments
            ),
        };
    }

    private static byte[] Seed(Form form, string first, byte[] second) =>
        [(byte)form, .. InferenceInput.Join(Utf8(first), second)];

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length < 2 || input.Length > MaxInputBytes)
            return;
        context.MarkIdentifyDone();
        Form form = FormOf(input.Span[0]);
        ReadOnlyMemory<byte> rest = input[1..];
        CancellationToken cancellation = context.CancellationToken;
        if (form == Form.Xhtml)
        {
            ReadXhtml(rest.Span);
            return;
        }

        ReadOnlyMemory<byte> first = InferenceInput.Take(ref rest);
        string text = InferenceInput.Text(first[..Math.Min(first.Length, LongestText)]);
        switch (form)
        {
            case Form.SentencePiece:
                CutWithPieces(text, rest.Span, cancellation);
                break;
            case Form.TokenizerJson:
                Encode(text, new() { ["tokenizer.json"] = rest }, cancellation);
                break;
            case Form.BytePairFiles:
                Encode(
                    text,
                    new()
                    {
                        ["vocab.json"] = InferenceInput.Take(ref rest),
                        ["merges.txt"] = InferenceInput.Take(ref rest),
                        ["tokenizer_config.json"] = rest,
                    },
                    cancellation
                );
                break;
            case Form.WordPieceFile:
                Encode(text, new() { ["vocab.txt"] = rest }, cancellation);
                break;
            case Form.Template:
                Render(text, Encoding.UTF8.GetString(rest.Span), cancellation);
                break;
            case Form.Schema:
                Answer(first.Span, rest.Span);
                break;
            case Form.ToolRequest:
                Request(text, InferenceInput.Take(ref rest).Span, Encoding.UTF8.GetString(rest.Span), cancellation);
                break;
            case Form.TaggedJsonCall:
                Call(ToolCallForm.TaggedJson, first.Span, rest.Span, cancellation);
                break;
            case Form.BareJsonCall:
                Call(ToolCallForm.BareJson, first.Span, rest.Span, cancellation);
                break;
            case Form.PromptedCall:
                Call(ToolCallForm.Prompted, first.Span, rest.Span, cancellation);
                break;
            case Form.TaggedParametersCall:
                Call(ToolCallForm.TaggedParameters, first.Span, rest.Span, cancellation);
                break;
            case Form.Arpa:
                InferenceInput.Score(rest, text, cancellation);
                break;
            default:
                Translate(text[..Math.Min(text.Length, LongestGameText)], rest, cancellation);
                break;
        }
    }

    private static void CutWithPieces(string text, ReadOnlySpan<byte> file, CancellationToken cancellation)
    {
        SentencePieceModel model = SentencePieceModel.Read(file, InferenceInput.Limits, cancellation);
        UnigramModel cutter = new(model, cancellation);
        ReadOnlySpan<byte> normalized = new SentencePieceNormalizer(model, cancellation).Normalize(text, cancellation);
        List<TokenPiece> pieces = [];
        cutter.Encode(normalized, pieces, cancellation);
        int length = pieces.Sum(piece => piece.Length);
        if (length != normalized.Length || pieces.Exists(piece => (uint)piece.Token >= (uint)model.Pieces.Count))
            throw new InvalidOperationException($"The pieces have {length} of {normalized.Length} bytes.");
    }

    private static void Encode(string text, Dictionary<string, ReadOnlyMemory<byte>> files, CancellationToken cancellation) =>
        InferenceInput.Encode(
            TextTokenizer.Open(
                name => files.TryGetValue(name, out ReadOnlyMemory<byte> file) ? file.ToArray() : null,
                InferenceInput.Limits,
                cancellation
            ),
            text,
            cancellation
        );

    private static void Render(string content, string template, CancellationToken cancellation)
    {
        ChatTemplate parsed = ChatTemplate.Parse(template, InferenceInput.Limits, cancellation);
        TemplateMessage[] messages = [new("system", content), new("user", $"{Mark}{content}{Mark}"), new("assistant", $"{Mark}")];
        TemplatePrompt prompt = parsed.Render(
            new TemplateInput(messages) { SpecialTokens = SpecialTokens, Thinking = content.Length % 2 == 0 },
            cancellation
        );
        CheckTrusted(prompt, template);
    }

    // The schema of a tool stands for the arguments of a call too, where a member may be there twice.
    private static void Request(string content, ReadOnlySpan<byte> json, string template, CancellationToken cancellation)
    {
        ConversationWriter writer = new(
            ChatTemplate.Parse(template, InferenceInput.Limits, cancellation),
            SpecialTokens,
            TimeProvider.System
        );
        if (ReadObject(json, allowDuplicates: true) is not { } arguments)
            return;
        TemplateTool[] tools = ReadObject(json, allowDuplicates: false) is { } schema
            ? [new(Tool, $"{Mark}{content}", schema)]
            : [];
        TemplateCall first = new($"{Mark}1", Tool, arguments),
            second = new("2", $"{Mark}", arguments);
        TemplateMessage[] messages =
        [
            new("system", content),
            new("user", $"{Mark}{content}{Mark}"),
            new("assistant", "") { Reasoning = $"{Mark}{content}", Calls = [first, second] },
            new("tool", $"{Mark}{content}") { Answered = first },
            new("tool", content) { Answered = second },
            new("assistant", $"{Mark}"),
        ];
        bool? isThinking = (content.Length % 3) switch
        {
            0 => null,
            1 => true,
            _ => false,
        };
        TemplatePrompt prompt = writer.Write(messages, tools, isThinking, cancellation);
        CheckTrusted(prompt, template);
        writer.FindAnswerStart(prompt, messages, tools, isThinking, cancellation);
    }

    private static JsonElement? ReadObject(ReadOnlySpan<byte> json, bool allowDuplicates)
    {
        try
        {
            JsonElement value = JsonText.Parse(json, allowDuplicates);
            return value.ValueKind == JsonValueKind.Object ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void CheckTrusted(TemplatePrompt prompt, string template)
    {
        int end = 0;
        // An escape writes the mark without having it.
        bool canWriteMark = template.Contains(Mark) || template.Contains("e000", StringComparison.OrdinalIgnoreCase);
        foreach (Range range in prompt.Trusted)
        {
            (int start, int length) = range.GetOffsetAndLength(prompt.Text.Length);
            if (length == 0 || start < end)
                throw new InvalidOperationException($"The trusted range {range} is empty or out of order.");
            if (!canWriteMark && prompt.Text.AsSpan(start, length).Contains(Mark))
                throw new InvalidOperationException($"The trusted range {range} has text of a message.");
            end = start + length;
        }
    }

    // The choices of the model are bytes.
    private static void Answer(ReadOnlySpan<byte> choices, ReadOnlySpan<byte> schema)
    {
        OutputConstraint constraint;
        try
        {
            if (JsonNode.Parse(schema) is not JsonObject parsed)
                return;
            constraint = OutputConstraint.FromJsonSchema(parsed);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return;
        }

        Follow(constraint, choices, answer =>
        {
            Utf8JsonReader reader = new(answer);
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
        });
    }

    // The choices are those of a model that calls one of two tools. Their number tells whether the first one is strict.
    private static void Call(
        ToolCallForm form,
        ReadOnlySpan<byte> choices,
        ReadOnlySpan<byte> json,
        CancellationToken cancellation
    )
    {
        // A ChatTool takes no other schema.
        if (
            ReadObject(json, allowDuplicates: false) is not { } schema
            || !schema.TryGetProperty("type", out JsonElement type)
            || type.ValueKind != JsonValueKind.String
            || !type.ValueEquals("object")
        )
            return;
        bool isStrict = choices.Length % 2 == 0;
        ToolGrammar grammar;
        OutputConstraint? alone = null;
        try
        {
            grammar = ToolGrammar.Create(form, [new(Tool, schema, isStrict), OtherTool.Value], cancellation);
            if (isStrict && form != ToolCallForm.TaggedParameters)
                alone = new OutputConstraint(JsonSchemaGrammar.Create(schema, Grammar.MaxLevels));
        }
        catch (ArgumentException)
        {
            return;
        }

        string[] properties =
            schema.TryGetProperty("properties", out JsonElement members) && members.ValueKind == JsonValueKind.Object
                ? [.. members.EnumerateObject().Select(member => member.Name)]
                : [];
        Follow(grammar.Call, choices, written =>
        {
            if (grammar.Opening is { } opening && Vocabulary.Write(opening, written) != (true, true))
                throw new InvalidOperationException($"'{Encoding.UTF8.GetString(written)}' is a call and does not begin as one.");
            (string name, string arguments) = grammar.Read(written);
            if (name != Tool && name != OtherTool.Value.Name)
                throw new InvalidOperationException($"The call names '{name}', which is no tool.");
            JsonElement value = JsonText.Parse(arguments, allowDuplicates: true);
            if (value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"The arguments '{arguments}' are no object.");
            if (name != Tool)
                return;
            if (alone is not null && !Vocabulary.Fits(alone, arguments))
                throw new InvalidOperationException($"The arguments '{arguments}' do not fit the schema.");
            if (form != ToolCallForm.TaggedParameters)
                return;
            string[] names = [.. value.EnumerateObject().Select(member => member.Name)];
            if (!names.SequenceEqual(properties.Where(names.Contains)))
                throw new InvalidOperationException($"The arguments '{arguments}' are not in the order of the schema.");
        });
    }

    private delegate void AnswerCheck(ReadOnlySpan<byte> answer);

    // One that is not allowed stands for one of those that are. Each complete answer is checked.
    private static void Follow(OutputConstraint constraint, ReadOnlySpan<byte> choices, AnswerCheck check)
    {
        GrammarMatcher matcher = constraint.Match(Vocabulary.Bytes);
        float[] logits = new float[Vocabulary.EndOfBytes + 1];
        List<int> allowed = [];
        ArrayBufferWriter<byte> answer = new();
        foreach (byte choice in choices[..Math.Min(choices.Length, LongestAnswer)])
        {
            Array.Clear(logits);
            bool canGoOn = matcher.Apply(logits);
            allowed.Clear();
            for (int token = 0; token < Vocabulary.EndOfBytes; token++)
            {
                if (logits[token] == 0)
                    allowed.Add(token);
            }

            bool canEnd = logits[Vocabulary.EndOfBytes] == 0;
            if (canEnd != matcher.IsComplete || canGoOn != (canEnd || allowed.Count > 0) || !canGoOn)
                throw new InvalidOperationException($"After '{Encoding.UTF8.GetString(answer.WrittenSpan)}' nothing can follow.");
            if (allowed.Count == 0)
                return;
            byte next = logits[choice] == 0 ? choice : (byte)allowed[choice % allowed.Count];
            if (next != choice && matcher.TryAccept(choice))
                throw new InvalidOperationException($"The byte {choice} is banned and was accepted.");
            if (!matcher.TryAccept(next))
                throw new InvalidOperationException($"The byte {next} is allowed and was refused.");
            answer.Write([next]);
            if (matcher.IsComplete)
                check(answer.WrittenSpan);
        }
    }

    private static void ReadXhtml(ReadOnlySpan<byte> document)
    {
        EpubTextMap map = EpubTextMap.Read(document);
        if (!map.Apply([]).AsSpan().SequenceEqual(document))
            throw new InvalidOperationException("A document without an edit changed.");
        if (map.Passages.Count == 0)
            return;
        int changed = document.Length % map.Passages.Count;
        EpubTextMap after = EpubTextMap.Read(map.Apply([new EpubTextEdit(changed, 0, 0, Inserted)]));
        string[] wanted = [.. map.Passages.Select(passage => passage.Text)];
        wanted[changed] = Inserted + wanted[changed];
        if (!after.Passages.Select(passage => passage.Text).SequenceEqual(wanted))
            throw new InvalidOperationException($"Text before the passage {changed} changed more than that passage.");
    }

    // A line of the script is what the model writes for the next text that it is asked for. A star is the marker that is due,
    // every other byte a token. A line that ends with ! leaves the other markers out, and one with ~ never ends.
    private static void Translate(string text, ReadOnlyMemory<byte> script, CancellationToken cancellation)
    {
        int next = 0;
        MarianTranslatorOptions options = new() { Glossary = [new GlossaryTerm("so.", "thus")], Category = "ui" };
        SpaceRangerText.Configure(options);
        SearchSizes sizes = new(Texts: 32, Beams: 4, MostTokens: 64, CacheRows: 16_384, SourceRows: 4096, Positions: 64);
        TextPipeline pipeline = new(Letters.Value, sizes, Search, options);
        // Nothing of it waits, and a text of this length stays on its thread.
        MarianTranslation translation = pipeline.TranslateAsync(text, cancellation).GetAwaiter().GetResult();
        if (translation.Text is null == translation.Error is null)
            throw new InvalidOperationException("A translation has both a text and an error, or neither.");
        if (
            translation.Text is { } written
            && (
                !Find(SpaceRangerText.ProtectedText, text)
                    .Order(StringComparer.Ordinal)
                    .SequenceEqual(Find(SpaceRangerText.ProtectedText, written).Order(StringComparer.Ordinal))
            )
        )
            throw new InvalidOperationException($"The translation '{written}' has other tags or values than '{text}'.");

        Task<SearchResult>[] Search(IReadOnlyList<SearchRequest> requests) =>
            [.. requests.Select(request => Task.FromResult(new SearchResult([Write(request)])))];

        Hypothesis Write(SearchRequest request)
        {
            ReadOnlySpan<byte> line = script.Span[next..];
            int end = line.IndexOf((byte)'\n');
            line = end < 0 ? line : line[..end];
            next = Math.Min(next + line.Length + 1, script.Length);
            bool isComplete = !line.EndsWith("~"u8),
                isWhole = !line.EndsWith("!"u8);
            Queue<int> due = new(request.Source.Where(token => request.Tags.Contains(token) || request.Values.Contains(token)));
            List<int> tokens = [];
            foreach (byte choice in line[..Math.Min(line.Length, request.Limit)])
            {
                if (choice == '*' && due.TryDequeue(out int marker))
                    tokens.Add(marker);
                else
                    tokens.Add(Letters.Value.TargetTokens[choice % Letters.Value.TargetTokens.Count]);
            }

            if (isWhole)
                tokens.AddRange(due);
            tokens.RemoveAll(token => token == Letters.Value.EndToken);
            return new Hypothesis([.. tokens], -0.5f, isComplete);
        }

        static IEnumerable<string> Find(Regex pattern, string text) => pattern.Matches(text).Select(match => match.Value);
    }

    // A piece for each character that a text of the game often has, and four markers of each kind.
    private static MarianTokenizer CreateLetters()
    {
        string[] letters =
        [
            .. Enumerable.Range('!', 94).Select(letter => ((char)letter).ToString()),
            .. Enumerable.Range('а', 32).Select(letter => ((char)letter).ToString()),
        ];
        byte[] pieces =
        [
            .. SentencePieceFile.Piece("<unk>", 0, SentencePieceType.Unknown),
            .. SentencePieceFile.Piece("</s>", 0, SentencePieceType.Control),
            .. SentencePieceFile.Piece("▁", -2),
            .. letters.SelectMany(letter => SentencePieceFile.Piece(letter, -3)),
        ];
        string[] words = ["</s>", "<unk>", "<pad>", "▁", .. letters];
        string[] markers = ["⦃#ui⦄", .. "TVF".SelectMany(kind => Enumerable.Range(0, 4).Select(number => $"⦃{kind}{number}⦄"))];
        Dictionary<string, byte[]> files = new()
        {
            ["source.spm"] = pieces,
            ["target.spm"] = pieces,
            ["vocab.json"] = Numbers(words, 0),
            ["added_tokens.json"] = Numbers(markers, words.Length),
        };
        return MarianTokenizer.Open(files.GetValueOrDefault, InferenceInput.Limits);

        static byte[] Numbers(string[] words, int first) =>
            TokenizerFiles.Write(TokenizerFiles.Numbers(words.Select((word, number) => (word, first + number))));
    }
}
