using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Serialization;
using Darkraise.Inference;
using Darkraise.Llm;

namespace Darkraise.AotTests.Modules;

internal enum LampColor
{
    Red,
    Green,
}

internal sealed record Lamp(LampColor Color, bool IsOn);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Lamp))]
internal sealed partial class LampJson : JsonSerializerContext;

internal static partial class InferenceChecks
{
    private const string PlainTemplate =
        "{{ bos_token }}{% for m in messages %}{{ m.role }}: {{ m.content }}\n{% endfor %}assistant:";

    private static void RegisterModels(List<Check> checks)
    {
        checks.Add(new("Inference", "a language model reads its template and gives typed answers as a chat client", Chat));
        RegisterTools(checks);
    }

    private static void Chat(CheckContext context)
    {
        string path = WriteLanguageModel(context, AddTokenizer(ReadLanguageModel(), PlainTemplate));
        using LanguageModel model = LanguageModel.Load(path, options => options.Threads = 2);
        using IChatClient client = model.AsChatClient();
        ChatOptions options = new() { System = "Be short.", Temperature = 0 };
        ChatOptions shorter = options with { MaxOutputTokens = 30 };

        ChatResponse text = client.CompleteAsync("Which lamp?", shorter).GetAwaiter().GetResult();
        ChatResponse again = client.CompleteAsync("Which lamp?", shorter).GetAwaiter().GetResult();
        // The numbers of the model are made up, so the schema alone makes it an answer.
        ChatResponse<Lamp> typed = client.CompleteAsync("Which lamp?", LampJson.Default.Lamp, options).GetAwaiter().GetResult();
        ChatResponse file = client
            .CompleteAsync(
                new ChatRequest { Messages = [new ChatMessage(ChatRole.User, [new FilePart(new byte[] { 1 }, "image/png")])] }
            )
            .GetAwaiter()
            .GetResult();

        int asked = "<s>system: Be short.\nuser: Which lamp?\nassistant:".Length - "<s>".Length + 1;
        context.Require(
            text.Error is null
                && text.Usage?.InputTokens == asked
                && again.Text == text.Text
                && again.Usage?.CacheReadTokens > 15,
            $"the answer is {text.Text} with {text.Usage} and {text.Error}, and then {again.Text} with {again.Usage}"
        );
        context.Require(typed is { Error: null, Value: not null }, $"the typed answer is {typed.Text} with {typed.Error}");
        context.Require(file.Error?.Kind == LlmErrorKind.Unsupported, $"a picture gives {file.Error}");
    }

    // The tiny model has no tokenizer, so it gets one with a token for each character but those that the marks replace.
    private static byte[] AddTokenizer(byte[] model, string template, params string[] marks)
    {
        const int text = 8,
            list = 9,
            number = 4,
            header = 24;
        string[] tokens =
        [
            "</s>",
            "<s>",
            "\u010A",
            "\u0120",
            .. marks,
            .. Enumerable
                .Range('!', 93)
                .Select(character => ((char)character).ToString())
                .Except("$%&"[..(1 + marks.Length)].Select(character => character.ToString())),
        ];
        using MemoryStream added = new();
        using (BinaryWriter writer = new(added, Encoding.UTF8, leaveOpen: true))
        {
            WriteText("tokenizer.ggml.model", "gpt2");
            WriteText("tokenizer.ggml.pre", "qwen2");
            WriteText("tokenizer.chat_template", template);
            WriteList("tokenizer.ggml.tokens", text, tokens.Length);
            foreach (string token in tokens)
                WriteBytes(token);
            WriteList("tokenizer.ggml.token_type", number, tokens.Length);
            for (int i = 0; i < tokens.Length; i++)
                writer.Write(
                    i < 2 ? 3
                    : marks.Contains(tokens[i]) ? 4
                    : 1
                );
            WriteList("tokenizer.ggml.merges", text, 0);
            WriteBytes("tokenizer.ggml.bos_token_id");
            writer.Write(number);
            writer.Write(1);
            // The weights begin at a multiple of 32 bytes, so what is put before them has such a length.
            const string padding = "test.padding";
            int length = (int)added.Length + sizeof(long) + padding.Length + sizeof(int) + sizeof(long);
            WriteText(padding, new string(' ', (32 - length % 32) % 32));

            void WriteText(string name, string value)
            {
                WriteBytes(name);
                writer.Write(text);
                WriteBytes(value);
            }

            void WriteList(string name, int type, int count)
            {
                WriteBytes(name);
                writer.Write(list);
                writer.Write(type);
                writer.Write((long)count);
            }

            void WriteBytes(string value)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(value);
                writer.Write((long)bytes.Length);
                writer.Write(bytes);
            }
        }

        const int notes = 8,
            countOfNotes = 16;
        BinaryPrimitives.WriteInt64LittleEndian(
            model.AsSpan(countOfNotes),
            BinaryPrimitives.ReadInt64LittleEndian(model.AsSpan(countOfNotes)) + notes
        );
        return [.. model[..header], .. added.ToArray(), .. model[header..]];
    }
}
