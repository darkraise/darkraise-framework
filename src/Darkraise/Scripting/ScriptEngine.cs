using System.Diagnostics;
using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting;

/// <summary>
/// A JavaScript engine: one global environment in which classic scripts run, one task at a time, on the thread that
/// calls it. Scripts evaluated one after another share their global variables, as a page's scripts do.
/// </summary>
/// <remarks>
/// Each call to <see cref="Evaluate"/> or <see cref="RunMicrotasks"/> is a task held to
/// <see cref="ScriptLimits.TaskTimeout"/> by the clock of <see cref="ScriptEngineOptions.Clock"/>. A script that throws,
/// runs too long or is refused comes back as a <see cref="ScriptError"/>; the engine stays usable.
/// </remarks>
public sealed class ScriptEngine
{
    private readonly Realm _realm;
    private int _tasks;

    /// <summary>Creates an engine with a fresh global environment.</summary>
    public ScriptEngine(ScriptEngineOptions? options = null)
    {
        options ??= new ScriptEngineOptions();
        Limits = options.Limits;
        Func<TimeSpan> clock = options.Clock ?? StopwatchClock();
        _realm = new Realm(Limits, clock, options.Console);
    }

    /// <summary>Gets the caps scripts are held to.</summary>
    public ScriptLimits Limits { get; }

    internal Realm Realm => _realm;

    /// <summary>
    /// Runs a classic script and returns the value of the last expression statement it ran, or the error that stopped
    /// it: a syntax error before anything runs, an uncaught exception, or the end of its time.
    /// </summary>
    /// <param name="source">The script's text.</param>
    /// <param name="cancellationToken">Cancels reading the script; once it runs, only its deadline stops it.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="source"/> is null.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled while the script is read.</exception>
    public ScriptResult Evaluate(string source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ParseResult parsed = ScriptParser.Parse(source, Limits, cancellationToken);
        if (parsed.Error is { } syntaxError)
            return new ScriptResult(JsValue.Undefined, syntaxError);
        ProgramCode program;
        try
        {
            program = Compiler.Compile(parsed.Program!, new ScriptSource(source));
        }
        catch (ScriptSyntaxException e)
        {
            return new ScriptResult(JsValue.Undefined, e.ToError());
        }
        return RunTask(() =>
        {
            _realm.DeclareGlobals(program);
            return _realm.Interpreter.RunProgram(program.Code);
        });
    }

    /// <summary>Runs the queued promise jobs until none is left, as one task.</summary>
    /// <returns>The error that ended a job, or null.</returns>
    public ScriptError? RunMicrotasks() => _realm.Microtasks.Count == 0 ? null : RunTask(_realm.DrainMicrotasks).Error;

    // A task: the outermost one sets the deadline; a deadline passed inside a nested one ends the outermost.
    internal ScriptResult RunTask(Func<JsValue> body)
    {
        bool outermost = _tasks++ == 0;
        if (outermost)
            _realm.Interpreter.Deadline = _realm.Clock() + Limits.TaskTimeout;
        try
        {
            return new ScriptResult(body(), null);
        }
        catch (JsException e)
        {
            return new ScriptResult(JsValue.Undefined, ErrorOf(e));
        }
        catch (ScriptDeadlineException e) when (outermost)
        {
            (int line, int column) = Locate(e.Position);
            string message = $"The script ran longer than {Limits.TaskTimeout.TotalMilliseconds:0} ms";
            return new ScriptResult(
                JsValue.Undefined,
                new ScriptError(ScriptErrorKind.Timeout, "TimeoutError", message, line, column)
            );
        }
        finally
        {
            if (--_tasks == 0)
                _realm.Interpreter.Deadline = TimeSpan.MaxValue;
        }
    }

    private ScriptError ErrorOf(JsException exception)
    {
        JsValue value = _realm.Materialize(exception);
        SourcePosition position = value.ObjectOrNull is JsError { Position.IsKnown: true } error
            ? error.Position
            : exception.Position;
        (int line, int column) = Locate(position);
        string name = "";
        string message;
        if (value.ObjectOrNull is { } obj)
        {
            name = DataString(obj, "name") ?? "";
            message = DataString(obj, "message") ?? (obj is JsError ? "" : $"#<{obj.Class}>");
        }
        else
            message = value.ToString();
        return new ScriptError(ScriptErrorKind.Exception, name, message, line, column);
    }

    // A string data property, read without running any getter.
    private static string? DataString(JsObject obj, string name)
    {
        for (JsObject? o = obj; o is not null; o = o.Prototype)
        {
            if (o.TryGetOwnProperty(name, out PropertyDescriptor descriptor))
                return !descriptor.IsAccessor && descriptor.Value.IsString ? descriptor.Value.AsStringUnchecked : null;
        }
        return null;
    }

    private static (int Line, int Column) Locate(SourcePosition position) =>
        position.Source is { } source ? source.Locate(position.Offset) : (1, 1);

    private static Func<TimeSpan> StopwatchClock()
    {
        long start = Stopwatch.GetTimestamp();
        return () => Stopwatch.GetElapsedTime(start);
    }
}

/// <summary>The options of a <see cref="ScriptEngine"/>.</summary>
public sealed class ScriptEngineOptions
{
    /// <summary>Gets the caps scripts are held to. Defaults to <see cref="ScriptLimits.Default"/>.</summary>
    public ScriptLimits Limits { get; init; } = ScriptLimits.Default;

    /// <summary>
    /// Gets the monotonic clock that deadlines are measured on, or null for a <see cref="Stopwatch"/>. The engine reads
    /// it when a task starts and every 4,096 instructions; a test clock may advance itself on each read.
    /// </summary>
    public Func<TimeSpan>? Clock { get; init; }

    /// <summary>Gets what receives <c>console</c> messages, or null to drop them.</summary>
    public Action<ScriptConsoleLevel, string>? Console { get; init; }
}

/// <summary>What a script gave: its completion value, or the error that stopped it.</summary>
public readonly struct ScriptResult
{
    /// <summary>Creates a result.</summary>
    public ScriptResult(JsValue value, ScriptError? error)
    {
        Value = value;
        Error = error;
    }

    /// <summary>Gets the value of the last expression statement the script ran; undefined after an error.</summary>
    public JsValue Value { get; }

    /// <summary>Gets the error that stopped the script, or null when it ran to its end.</summary>
    public ScriptError? Error { get; }

    /// <summary>Gets whether the script ran to its end.</summary>
    public bool Succeeded => Error is null;
}

/// <summary>The level of a <c>console</c> message.</summary>
public enum ScriptConsoleLevel
{
    /// <summary><c>console.log</c>.</summary>
    Log,

    /// <summary><c>console.debug</c>.</summary>
    Debug,

    /// <summary><c>console.info</c>.</summary>
    Info,

    /// <summary><c>console.warn</c>.</summary>
    Warn,

    /// <summary><c>console.error</c>.</summary>
    Error,
}
