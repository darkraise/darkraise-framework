using System.Text;
using System.Text.Json;
using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>js-parse</c> target: the input, read as UTF-8, is parsed as a classic script under the default
/// <see cref="Darkraise.Scripting.ScriptLimits"/>, its scopes resolved, and every node of the tree visited. An input that
/// starts with a control character goes to one of the engine's other parsers of a page's text instead: U+0001 makes a
/// regular expression of the rest (the flags up to the first line break, then the pattern) and runs it, U+0002 is
/// <c>JSON.parse</c> and U+0003 <c>Date.parse</c>.
/// </summary>
/// <remarks>
/// A malformed or over-deep script is a <see cref="Darkraise.Scripting.ScriptError"/>, never an exception, so any
/// exception is a crash. The nesting cap bounds the parser's recursion and the tree's height.
/// </remarks>
public static class JsParseTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the parser.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "js-parse",
            ["Darkraise.Scripting"],
            [
                "src/Darkraise/Scripting",
                "tests/Darkraise.Imaging.Testing/Fuzzing/JsParseTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "js-parse.dict",
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        string source = Encoding.UTF8.GetString(input.Span);
        context.MarkIdentifyDone();
        if (source[0] is >= '\u0001' and <= '\u0003')
        {
            RunInEngine(source[0], source[1..]);
            return;
        }

        ParseResult result = ScriptParser.Parse(source, null, context.CancellationToken);
        if (result.Program is { } program)
            _ = Visit(program);
        else
            _ = result.Error!.ToString();
    }

    // Under limits of its own, so that a pattern that backtracks without end or a deep value ends as a script's error.
    private static void RunInEngine(char mode, string text)
    {
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = new ScriptLimits
                {
                    TaskTimeout = TimeSpan.FromMilliseconds(250),
                    MaxTaskAllocation = 67_108_864,
                    MaxLiveBytes = 67_108_864,
                },
            }
        );
        int line = text.IndexOf('\n');
        _ = engine
            .Evaluate(
                mode switch
                {
                    '\u0001' =>
                        $"new RegExp({Literal(text[(line + 1)..])}, {Literal(line < 0 ? "" : text[..line])}).exec('aA1 _\\u00e9\\ud83d\\ude00-\\n b')",
                    '\u0002' => $"JSON.stringify(JSON.parse({Literal(text)}))",
                    _ => $"Date.parse({Literal(text)})",
                }
            )
            .Error?.ToString();
    }

    private static string Literal(string text) => $"\"{JsonEncodedText.Encode(text)}\"";

    private static int Visit(Node node)
    {
        var counter = new Counter();
        counter.Take(node);
        return counter.Count;
    }

    private sealed class Counter : NodeVisitor
    {
        public int Count { get; private set; }

        public override void Take(Node? child)
        {
            if (child is null)
                return;
            Count++;
            if (child is Identifier { Binding: { } binding })
                Count += binding.Name.Length;
            child.ShowChildren(this);
        }
    }
}
