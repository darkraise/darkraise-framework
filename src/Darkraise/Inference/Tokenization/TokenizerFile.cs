using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Inference.Tokenization;

/// <summary>What the readers of the files of a tokenizer share.</summary>
internal static class TokenizerFile
{
    /// <summary>Puts the name of the file before what is wrong with it.</summary>
    internal static void Named(string name, Action read) => Named(name, () =>
        {
            read();
            return true;
        });

    internal static T Named<T>(string name, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (MalformedFileException e)
        {
            throw new MalformedFileException($"{name}: {e.Message}", e);
        }
        catch (UnsupportedFormatException e)
        {
            throw new UnsupportedFormatException($"{name}: {e.Message}");
        }
        catch (InferenceLimitExceededException e)
        {
            throw new InferenceLimitExceededException($"{name}: {e.Message}");
        }
        // The last three are how the reader of JSON says that a value is of another kind, or a text has half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new MalformedFileException($"{name}: The JSON data is damaged: {e.Message}", e);
        }
    }

    /// <summary>Reads an object of texts and their numbers.</summary>
    internal static void ReadNumbers(ReadOnlySpan<byte> json, Action<string, int> add)
    {
        const string wanted = "an object of tokens and their numbers";
        Utf8JsonReader reader = new(json);
        Expect(reader.Read() && reader.TokenType == JsonTokenType.StartObject, wanted);
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string text = reader.GetString()!;
            int token = 0;
            Expect(reader.Read() && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out token), wanted);
            add(text, token);
        }

        ExpectEnd(ref reader);
    }

    /// <summary>Reads on, because the reader itself refuses what is cut off and what follows the end of the value.</summary>
    internal static void ExpectEnd(ref Utf8JsonReader reader) => reader.Read();

    internal static void Expect(bool condition, string wanted)
    {
        if (!condition)
            throw new MalformedFileException($"The JSON data is not {wanted}.");
    }
}
