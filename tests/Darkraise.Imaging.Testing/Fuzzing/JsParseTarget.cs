using System.Text;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>js-parse</c> target: the input, read as UTF-8, is parsed as a classic script under the default
/// <see cref="Darkraise.Scripting.ScriptLimits"/>, its scopes resolved, and every node of the tree visited.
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

        ParseResult result = ScriptParser.Parse(source, null, context.CancellationToken);
        if (result.Program is { } program)
            _ = Visit(program);
        else
            _ = result.Error!.ToString();
    }

    private static int Visit(Node node)
    {
        int count = 1;
        if (node is Identifier { Binding: { } binding })
            count += binding.Name.Length;
        foreach (Node? child in node.Children())
        {
            if (child is not null)
                count += Visit(child);
        }
        return count;
    }
}
