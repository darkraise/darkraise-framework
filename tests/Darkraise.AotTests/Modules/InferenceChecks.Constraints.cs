using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Inference;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Tokenization;
using Darkraise.Llm.Schemas;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterConstraints(List<Check> checks)
    {
        checks.Add(
            new(
                "Inference/Constraints",
                "a random model under a schema writes only JSON that can be read into the type",
                Constrain
            )
        );
        checks.Add(
            new("Inference/Constraints", "a schema that cannot be kept is refused, and others say what fits", CheckSchemas)
        );
    }

    private static void Constrain(CheckContext context)
    {
        (TokenTrie tokens, TextTokenizer tokenizer, int end) = OpenJsonVocabulary();
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(JsonSchemas.For(LlmChecksContext.Default.LlmReport));
        for (int seed = 0; seed < 50; seed++)
        {
            Random random = new(seed);
            GrammarMatcher matcher = constraint.Match(tokens);
            List<int> answer = [];
            float[] logits = new float[tokenizer.VocabularySize + 30];
            while (answer.Count < 20_000)
            {
                for (int i = 0; i < logits.Length; i++)
                    logits[i] = random.NextSingle();
                bool any = matcher.Apply(logits);
                int token = Array.IndexOf(logits, logits.Max());
                context.Require(any && matcher.TryAccept(token), $"the mask left the token {token}, which is not allowed");
                if (token == end)
                    break;
                answer.Add(token);
            }

            string json = tokenizer.Decode(answer);
            string? problem = JsonSchemas.Read(
                JsonElement.Parse(json),
                LlmChecksContext.Default.LlmReport,
                out LlmReport? report
            );
            context.Require(problem is null && report is not null, $"the answer {json} is refused: {problem}");
        }
    }

    private static void CheckSchemas(CheckContext context)
    {
        JsonObject schema = (JsonObject)
            JsonNode.Parse(
                """
                {"$ref": "#/$defs/node", "$defs": {"node": {"type": "object", "required": ["at", "count"], "properties": {
                  "at": {"type": "string", "format": "date"}, "count": {"type": "integer", "minimum": -3, "maximum": 120},
                  "next": {"anyOf": [{"$ref": "#/$defs/node"}, {"type": "null"}]}}}}}
                """
            )!;
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(schema);
        (TokenTrie tokens, TextTokenizer tokenizer, _) = OpenJsonVocabulary();
        foreach (
            (string answer, bool fits) in new[]
            {
                ("""{"at":"2024-02-29","count":120}""", true),
                ("""{"at":"2024-02-29","count":-3,"next":{"at":"1999-12-31","count":0,"next":null}}""", true),
                ("""{"at":"2023-02-29","count":1}""", false),
                ("""{"at":"2024-02-29","count":121}""", false),
                ("""{"at":"2024-02-29","count":1,"next":{}}""", false),
                ("""{"count":1}""", false),
            }
        )
        {
            GrammarMatcher matcher = constraint.Match(tokens);
            bool taken = tokenizer.Encode(answer).All(matcher.TryAccept) && matcher.IsComplete;
            context.Require(taken == fits, $"{answer} was {(taken ? "taken" : "refused")}");
        }

        schema["$defs"]!["node"]!["properties"]!["at"]!["pattern"] = "x";
        try
        {
            OutputConstraint.FromJsonSchema(schema);
            context.Require(false, "a pattern was taken");
        }
        catch (ArgumentException e)
        {
            context.Require(e.Message.Contains("#/$defs/node/properties/at/pattern", StringComparison.Ordinal), e.Message);
        }
    }

    /// <summary>A token for each sign of ASCII and for a few pieces of JSON.</summary>
    private static (TokenTrie Tokens, TextTokenizer Tokenizer, int End) OpenJsonVocabulary()
    {
        JsonObject vocabulary = [];
        // The files of GPT-2 write a space as Ġ and the end of a line as Ċ.
        foreach (
            string token in Enumerable
                .Range('!', 94)
                .Select(sign => ((char)sign).ToString())
                .Concat(["Ġ", "Ċ", "\":", "\",", "Ġ\""])
        )
            vocabulary.Add(token, vocabulary.Count);
        int end = vocabulary.Count;
        JsonObject file = new()
        {
            ["added_tokens"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = end,
                    ["content"] = "<|end|>",
                    ["special"] = true,
                }
            ),
            ["pre_tokenizer"] = new JsonObject
            {
                ["type"] = "ByteLevel",
                ["add_prefix_space"] = false,
                ["use_regex"] = false,
            },
            ["decoder"] = new JsonObject { ["type"] = "ByteLevel" },
            ["model"] = new JsonObject
            {
                ["type"] = "BPE",
                ["vocab"] = vocabulary,
                ["merges"] = new JsonArray("\" :", "\" ,", "Ġ \""),
            },
        };
        JsonSerializerOptions plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        TextTokenizer tokenizer = TextTokenizer.Open(
            name => name == "tokenizer.json" ? Encoding.UTF8.GetBytes(file.ToJsonString(plain)) : null,
            InferenceLimits.Default
        );
        return (new TokenTrie(tokenizer, [end]), tokenizer, end);
    }
}
