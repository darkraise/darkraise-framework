using System.Globalization;

namespace Darkraise.Remote.Sample;

/// <summary>
/// The options of a command line: each at most once, and all but <see cref="Legacy"/> with a value behind it. A reason never
/// repeats an argument, which may be a password that somebody has put there.
/// </summary>
internal sealed class CommandLine
{
    /// <summary>The option that allows weak algorithms. It has no value.</summary>
    public const string Legacy = "--legacy";

    private readonly Dictionary<string, string> _values = [];

    private CommandLine() { }

    public bool IsLegacy { get; private set; }

    /// <summary>The value of an option, or null when it is not there.</summary>
    public string? this[string option] => _values.GetValueOrDefault(option);

    /// <summary>Reads the options.</summary>
    /// <param name="args">The command line.</param>
    /// <param name="start">Where its options begin.</param>
    /// <param name="options">The options that it may have beside <see cref="Legacy"/>.</param>
    /// <param name="reason">What is wrong, or empty.</param>
    /// <returns>The options, or null when something is wrong.</returns>
    public static CommandLine? Read(IReadOnlyList<string> args, int start, IReadOnlyList<string> options, out string reason)
    {
        var line = new CommandLine();
        reason = "";
        for (int i = start; i < args.Count && reason.Length == 0; i++)
        {
            string option = args[i];
            if (option == Legacy)
            {
                reason = line.IsLegacy ? $"{option} is there twice" : "";
                line.IsLegacy = true;
            }
            else if (!options.Contains(option))
            {
                reason = $"argument {i + 1} is not one of the options";
            }
            else if (++i == args.Count || args[i].Length == 0)
            {
                reason = $"{option} has no value";
            }
            else if (!line._values.TryAdd(option, args[i]))
            {
                reason = $"{option} is there twice";
            }
        }

        return reason.Length == 0 ? line : null;
    }

    public static int? ReadPort(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 1 and <= 65535
            ? port
            : null;
}
