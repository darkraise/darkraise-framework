using System.Diagnostics;
using Darkraise.Imaging;

namespace Darkraise.Dlender;

/// <summary>Reads the arguments, runs a command and prints its answer as JSON.</summary>
internal static class DlenderProgram
{
    /// <summary>The command did its work; whether the gates hold is told by <c>ok</c>.</summary>
    private const int Done = 0;

    /// <summary>A file is wrong, missing or past a limit.</summary>
    private const int WrongInput = 1;

    private const int WrongArguments = 2;

    internal static readonly Dictionary<string, Func<Arguments, TextWriter, CancellationToken, Answer>> Commands = new()
    {
        ["look"] = (arguments, _, cancellationToken) => LookCommand.Run(arguments, cancellationToken),
        ["build"] = BuildCommand.Run,
        ["compare"] = (arguments, _, cancellationToken) => CompareCommand.Run(arguments, cancellationToken),
        ["mesh"] = MeshCommand.Run,
    };

    /// <summary>Runs a command.</summary>
    /// <param name="args">What was typed.</param>
    /// <param name="output">Where the answer goes, and nothing else.</param>
    /// <param name="progress">Where a command that makes several things tells of each that is done.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The exit code.</returns>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter progress, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            if (args is ["help", ..] || args.Any(arg => arg is "--help" or "-h"))
            {
                output.WriteLine(HelpText.Of(args));
                return Done;
            }

            if (args.Count == 0)
                throw new ArgumentsException("a command is missing");
            if (args[0] == "format")
            {
                output.WriteLine(HelpText.Format(args.Skip(1).ToArray()));
                return Done;
            }

            if (!Commands.TryGetValue(args[0], out Func<Arguments, TextWriter, CancellationToken, Answer>? command))
                throw new ArgumentsException(
                    $"'{args[0]}' is no command; the nearest is '{Arguments.Nearest(args[0], [.. Commands.Keys, "format"])}'"
                );
            Arguments arguments = Arguments.Parse(args.Skip(1));
            // Before the work, so that a name that cannot be used costs none.
            Since? since = Since.Of(arguments);
            Answer answer = command(arguments, progress, cancellationToken);
            answer.Seconds = Math.Round(Stopwatch.GetElapsedTime(started).TotalSeconds, 2);
            string? part = arguments.Text("--only") ?? arguments.Text("--part");
            if (since is null)
            {
                output.WriteLine(answer.ToJson());
                return Done;
            }

            IReadOnlyDictionary<string, string> set = arguments.Set();
            var asked = new Asked(args[0], arguments.Input, part, set, Variants.Given(arguments, set));
            output.WriteLine(since.Tell(answer, asked));
            return Done;
        }
        catch (ArgumentsException error)
        {
            return Refuse(
                WrongArguments,
                error.Message,
                args.Count > 0 && HelpText.Topics.ContainsKey(args[0])
                    ? $"dlender help {args[0]} tells its options"
                    : "dlender --help tells the commands"
            );
        }
        catch (OperationCanceledException)
        {
            return Refuse(WrongInput, "stopped before it was done");
        }
        catch (Exception error) when (error is FileFormatException or IOException or UnauthorizedAccessException)
        {
            return Refuse(WrongInput, error.Message);
        }
        catch (OutOfMemoryException)
        {
            return Refuse(
                WrongInput,
                "there is not enough memory for this: give a smaller mesh, smaller pictures, or fewer or larger cells"
            );
        }

        int Refuse(int code, params string[] errors)
        {
            output.WriteLine(new Refusal { Errors = errors }.ToJson());
            return code;
        }
    }
}

/// <summary>The arguments are wrong; the message says which and what is expected.</summary>
internal sealed class ArgumentsException(string message) : Exception(message);
