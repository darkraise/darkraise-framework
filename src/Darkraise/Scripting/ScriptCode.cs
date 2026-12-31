using System.Diagnostics;
using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting;

/// <summary>
/// A classic script read into code apart from an engine, on any thread, for one engine to run once
/// (<see cref="ScriptEngine.Run(ScriptCode)"/>).
/// </summary>
internal sealed class ScriptCode
{
    private ScriptCode(ScriptSource source) => Source = source;

    internal ScriptSource Source { get; }

    // Null when the script is not to be run: Error then says why.
    internal ProgramCode? Program { get; private init; }

    internal ScriptError? Error { get; private init; }

    // What reading it allocated.
    internal long Bytes { get; private init; }

    /// <summary>
    /// Reads a script under the limits that one task of an engine has: its time, here on a clock of its own, its memory and
    /// the length of its text.
    /// </summary>
    /// <returns>The code or its error; null when the text nests deeper than this thread's stack reaches.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static ScriptCode? Read(string text, object? origin, ScriptLimits limits, CancellationToken cancellationToken)
    {
        var source = new ScriptSource(text) { Origin = origin };
        var meter = new ReadingMeter(limits, cancellationToken);
        ReadingMeter? outer = Heap.EnterReading(meter);
        try
        {
            ParseResult parsed = ScriptParser.Parse(text, limits, cancellationToken);
            ProgramCode? program = parsed.Program is { } tree ? Compiler.Compile(tree, source) : null;
            return new ScriptCode(source)
            {
                Program = program,
                Error = parsed.Error?.WithOrigin(origin),
                Bytes = meter.Bytes,
            };
        }
        catch (ScriptSyntaxException e)
        {
            return new ScriptCode(source) { Error = e.ToError().WithOrigin(origin) };
        }
        catch (ScriptStoppedException e)
        {
            string name = e.Kind == ScriptErrorKind.Timeout ? "TimeoutError" : "RangeError";
            return new ScriptCode(source) { Error = new ScriptError(e.Kind, name, e.Message, 1, 1).WithOrigin(origin) };
        }
        catch (JsException)
        {
            return null;
        }
        finally
        {
            Heap.LeaveReading(outer);
        }
    }
}

/// <summary>
/// Holds the reading of a script outside of any engine to the time and the memory of one task. Used by one thread.
/// </summary>
internal sealed class ReadingMeter(ScriptLimits limits, CancellationToken token)
{
    private const int StepsPerCheck = 4096;

    private readonly long _start = Stopwatch.GetTimestamp();
    private int _steps = StepsPerCheck;

    public long Bytes { get; private set; }

    public void Count(long bytes)
    {
        Bytes += bytes;
        if (Bytes > limits.MaxTaskAllocation)
            throw new ScriptStoppedException(
                ScriptErrorKind.Limit,
                $"The script allocated more than {Heap.Megabytes(limits.MaxTaskAllocation)} in one task",
                default
            );
    }

    public void Step(int count)
    {
        _steps -= count;
        if (_steps > 0)
            return;
        _steps = StepsPerCheck;
        token.ThrowIfCancellationRequested();
        if (Stopwatch.GetElapsedTime(_start) >= limits.TaskTimeout)
            throw new ScriptStoppedException(
                ScriptErrorKind.Timeout,
                $"The script ran longer than {limits.TaskTimeout.TotalMilliseconds:0} ms",
                default
            );
    }
}
