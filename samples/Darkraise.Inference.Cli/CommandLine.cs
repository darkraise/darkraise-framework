using System.Globalization;

namespace Darkraise.Inference.Cli;

/// <summary>The command line is wrong.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>What follows a command: its arguments, and options. Every option has to be asked for before the command starts.</summary>
internal sealed class CommandLine
{
    private static readonly string[] WithValue =
    [
        "--threads",
        "--beams",
        "--category",
        "--file",
        "--out",
        "--rounds",
        "--grammar",
        "--ngrams",
        "--chat",
        "--server",
        "--accept",
        "--context",
        "--max-tokens",
        "--temperature",
        "--seed",
        "--system",
        "--schema",
        "--input",
        "--dimensions",
        "--query-prompt",
        "--document-prompt",
    ];

    private readonly List<string> _arguments = [];
    private readonly Dictionary<string, string> _values = [];
    private readonly HashSet<string> _flags = [];

    internal CommandLine(ReadOnlySpan<string> args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--")
            {
                _arguments.AddRange(args[(i + 1)..]);
                break;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
                _arguments.Add(arg);
            else if (!WithValue.Contains(arg))
                _flags.Add(arg);
            else if (++i == args.Length)
                throw new UsageException($"{arg} has no value");
            else
                _values[arg] = args[i];
        }
    }

    internal string? TakeValue(string option) => _values.Remove(option, out string? value) ? value : null;

    internal int? TakeNumber(string option, int least = 1) =>
        TakeValue(option) is not { } text ? null
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= least ? number
        : throw new UsageException($"{option} needs a whole number, {least} or above");

    internal bool TakeFlag(string flag) => _flags.Remove(flag);

    /// <summary>The arguments, once every option was taken that the command has.</summary>
    /// <param name="least">The fewest there can be.</param>
    /// <param name="most">The most.</param>
    internal IReadOnlyList<string> TakeArguments(int least, int most)
    {
        if (_flags.Concat(_values.Keys).FirstOrDefault() is { } unknown)
            throw new UsageException($"this command has no option {unknown}");
        if (_arguments.Count < least || _arguments.Count > most)
            throw new UsageException(_arguments.Count < least ? "an argument is missing" : "there are too many arguments");
        return _arguments;
    }
}
