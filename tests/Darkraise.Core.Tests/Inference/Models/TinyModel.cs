using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Files;
using Darkraise.Tests.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Models;

/// <summary>The tiny language models of the corpus with a tokenizer of one token for each character, as whole models on disk.</summary>
internal static class TinyModel
{
    internal const string Template =
        "{{ bos_token }}{% for m in messages %}{{ m.role }}: {{ m.content }}\n{% endfor %}assistant:{{ eos_token }}";

    /// <summary>The special tokens, the end of a line, the space, and most of the other characters of ASCII.</summary>
    internal static readonly string[] Tokens =
    [
        "</s>",
        "<s>",
        "<think>",
        "</think>",
        "\u010A",
        "\u0120",
        .. Enumerable.Range('!', 93).Select(character => ((char)character).ToString()).Except(["$", "%", "&"]),
    ];

    /// <summary>Writes a <c>.gguf</c> file.</summary>
    /// <param name="folder">Where to.</param>
    /// <param name="template">Its chat template; null for none.</param>
    /// <returns>Its path.</returns>
    internal static string WriteGguf(string folder, string? template = Template)
    {
        List<byte[]> notes =
        [
            GgufFile.Item("tokenizer.ggml.model", "gpt2"),
            GgufFile.Item("tokenizer.ggml.pre", "qwen2"),
            GgufFile.List("tokenizer.ggml.tokens", GgufFile.Str, (ulong)Tokens.Length, [.. Tokens.Select(GgufFile.Name)]),
            GgufFile.List(
                "tokenizer.ggml.token_type",
                GgufFile.I32,
                (ulong)Tokens.Length,
                [.. Tokens.Select((_, number) => BitConverter.GetBytes(number < 4 ? 3 : 1))]
            ),
            GgufFile.List("tokenizer.ggml.merges", GgufFile.Str, 0),
            GgufFile.Item("tokenizer.ggml.bos_token_id", 1),
            GgufFile.Item("tokenizer.ggml.eos_token_id", 0),
        ];
        if (template is not null)
            notes.Add(GgufFile.Item("tokenizer.chat_template", template));
        // The weights begin at a multiple of 32 bytes, and do so again when what is put before them has such a length.
        int length = notes.Sum(note => note.Length) + GgufFile.Item("test.padding", "").Length;
        notes.Add(GgufFile.Item("test.padding", new string(' ', (32 - length % 32) % 32)));

        const int countOfNotes = 16,
            header = 24;
        byte[] file = File.ReadAllBytes(DecoderCorpus.PathOf("llama3", isGguf: true));
        BinaryPrimitives.WriteUInt64LittleEndian(
            file.AsSpan(countOfNotes),
            BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(countOfNotes)) + (ulong)notes.Count
        );
        string path = Path.Combine(folder, "tiny.gguf");
        File.WriteAllBytes(path, [.. file[..header], .. notes.SelectMany(note => note), .. file[header..]]);
        return path;
    }

    /// <summary>Writes the files of a model of transformers.</summary>
    /// <param name="folder">Where to.</param>
    /// <param name="settings">Its <c>tokenizer_config.json</c>; null for none.</param>
    internal static void WriteFolder(string folder, JsonObject? settings)
    {
        foreach (string file in Directory.EnumerateFiles(DecoderCorpus.PathOf("llama", isGguf: false)))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        JsonObject vocabulary = [];
        foreach ((string token, int number) in Tokens.Select((token, number) => (token, number)).Skip(4))
            vocabulary.Add(token, number);
        JsonObject tokenizer = TokenizerFiles.ByteLevel();
        tokenizer["model"]!["vocab"] = vocabulary;
        tokenizer["model"]!["merges"] = new JsonArray();
        tokenizer["added_tokens"] = new JsonArray([
            .. Tokens[..4]
                .Select(
                    (token, number) =>
                        new JsonObject
                        {
                            ["id"] = number,
                            ["content"] = token,
                            ["single_word"] = false,
                            ["lstrip"] = false,
                            ["rstrip"] = false,
                            ["normalized"] = false,
                            ["special"] = true,
                        }
                ),
        ]);
        File.WriteAllBytes(Path.Combine(folder, "tokenizer.json"), TokenizerFiles.Write(tokenizer));
        if (settings is not null)
            File.WriteAllBytes(Path.Combine(folder, "tokenizer_config.json"), TokenizerFiles.Write(settings));
    }
}
