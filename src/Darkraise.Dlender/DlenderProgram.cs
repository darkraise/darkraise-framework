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

    private static readonly Dictionary<string, Func<Arguments, CancellationToken, Answer>> Commands = new()
    {
        ["look"] = LookCommand.Run,
        ["build"] = BuildCommand.Run,
        ["compare"] = CompareCommand.Run,
        ["mesh"] = MeshCommand.Run,
    };

    public static int Run(IReadOnlyList<string> args, TextWriter output, CancellationToken cancellationToken)
    {
        if (args.Any(arg => arg is "--help" or "-h") || args is ["help", ..])
        {
            output.WriteLine(HelpText.All);
            return Done;
        }

        long started = Stopwatch.GetTimestamp();
        try
        {
            if (args.Count == 0)
                throw new ArgumentsException("a command is missing");
            if (args[0] == "format")
            {
                output.WriteLine(HelpText.Format(args.Skip(1).ToArray()));
                return Done;
            }

            if (!Commands.TryGetValue(args[0], out Func<Arguments, CancellationToken, Answer>? command))
                throw new ArgumentsException(
                    $"'{args[0]}' is no command; the nearest is '{Arguments.Nearest(args[0], [.. Commands.Keys, "format"])}'"
                );
            Answer answer = command(Arguments.Parse(args.Skip(1)), cancellationToken);
            answer.Seconds = Math.Round(Stopwatch.GetElapsedTime(started).TotalSeconds, 2);
            output.WriteLine(answer.ToJson());
            return Done;
        }
        catch (ArgumentsException error)
        {
            return Refuse(WrongArguments, error.Message, "dlender --help tells the commands and their options");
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
