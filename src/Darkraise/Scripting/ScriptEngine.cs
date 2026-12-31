using System.Diagnostics;
using System.Runtime.ExceptionServices;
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
/// <see cref="ScriptLimits.TaskTimeout"/> by the clock of <see cref="ScriptEngineOptions.Clock"/> and to
/// <see cref="ScriptLimits.MaxTaskAllocation"/>. A script that throws, runs or allocates too much or is refused comes
/// back as a <see cref="ScriptError"/>, and the engine stays usable, but for one that holds more than
/// <see cref="ScriptLimits.MaxLiveBytes"/>: it stops the engine (<see cref="StoppedBy"/>), as does an exception that is
/// no script's (<see cref="ScriptErrorKind.Internal"/>).
/// </remarks>
public sealed class ScriptEngine
{
    private readonly Realm _realm;
    private readonly Action<ScriptError>? _unhandledRejection;
    private readonly bool _containsFaults;
    private int _tasks;
    private TimeSpan _taskStart;

    /// <summary>Creates an engine with a fresh global environment.</summary>
    public ScriptEngine(ScriptEngineOptions? options = null)
    {
        options ??= new ScriptEngineOptions();
        Limits = options.Limits;
        Func<TimeSpan> clock = options.Clock ?? StopwatchClock();
        _realm = new Realm(Limits, clock, options.Console);
        _unhandledRejection = options.UnhandledRejection;
        _containsFaults = options.ContainsFaults ?? ContainsFaultsByDefault;
        _realm.TimeZone = options.TimeZone ?? TimeZoneInfo.Local;
        if (options.WallClock is { } wallClock)
            _realm.WallClock = wallClock;
    }

    /// <summary>Gets the caps scripts are held to.</summary>
    public ScriptLimits Limits { get; }

    /// <summary>
    /// Gets the error that stopped the engine for good, because its scripts held more than
    /// <see cref="ScriptLimits.MaxLiveBytes"/> or a fault that is no script's ended one, or null while it runs scripts.
    /// Every later task gives this error.
    /// </summary>
    public ScriptError? StoppedBy { get; private set; }

    internal Realm Realm => _realm;

    // Whether an exception that is no script's ends the task and the engine. The tests' processes turn it off, so that
    // such an exception, a fault of ours, reaches the test that met it.
    internal static bool ContainsFaultsByDefault { get; set; } = true;

    // Told, once an outermost task has ended, when it did, how long it ran (the time in a dialog left out) and what ended it.
    internal Action<TimeSpan, TimeSpan, ScriptError?>? TaskEnded { get; set; }

    // Whether a task is running, whatever called us from it.
    internal bool IsBusy => _tasks > 0;

    // Runs nothing more.
    internal void Stop(ScriptError error) => StoppedBy ??= error;

    // The running task waited this long in a dialog of the host: it counts neither for its deadline nor for its time.
    internal void Exclude(TimeSpan time)
    {
        if (_tasks == 0)
            return;
        _taskStart += time;
        _realm.Interpreter.Deadline += time;
    }

    /// <summary>
    /// Runs a classic script and returns the value of the last expression statement it ran, or the error that stopped
    /// it: a syntax error before anything runs, an uncaught exception, or the end of its time or memory.
    /// </summary>
    /// <param name="source">The script's text.</param>
    /// <param name="cancellationToken">Cancels reading the script; once it runs, only its deadline stops it.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="source"/> is null.</exception>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled while the script is read.</exception>
    public ScriptResult Evaluate(string source, CancellationToken cancellationToken = default) =>
        EvaluateScript(source, null, cancellationToken);

    // A script the host found somewhere: its errors carry the origin (ScriptError.Origin).
    internal ScriptResult EvaluateScript(string source, object? origin, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        var script = new ScriptSource(source) { Origin = origin };
        (ProgramCode? program, ScriptError? error) = Read(
            () =>
            {
                ParseResult parsed = ScriptParser.Parse(source, Limits, cancellationToken);
                return parsed.Error is { } syntaxError ? (null, syntaxError) : (Compiler.Compile(parsed.Program!, script), null);
            },
            origin
        );
        return program is null ? new ScriptResult(JsValue.Undefined, error) : RunScript(program, script);
    }

    private ScriptResult RunScript(ProgramCode program, ScriptSource script) =>
        RunTask(() =>
        {
            _realm.DeclareGlobals(program, new SourcePosition(script, 0));
            return _realm.Interpreter.RunProgram(program.Code);
        });

    // Runs a script that was read apart, which ends in what EvaluateScript gives for its text.
    internal ScriptResult Run(ScriptCode code)
    {
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        if (code.Program is not { } program)
            return new ScriptResult(JsValue.Undefined, code.Error);
        _realm.Heap.Grow(code.Bytes);
        return RunScript(program, code.Source);
    }

    // Runs a module that imports nothing: strict, in a scope of its own, `this` undefined, with import.meta's url. The
    // result is undefined; `failed` is told of an error after its first await.
    internal ScriptResult EvaluateModule(string source, string url, object? origin, Action<ScriptError> failed)
    {
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        var script = new ScriptSource(source) { Origin = origin };
        (ProgramCode? program, ScriptError? error) = Read(
            () => (Compiler.Compile(ScriptParser.ParseModule(source, Limits, CancellationToken.None), script), null),
            origin
        );
        if (program is null)
            return new ScriptResult(JsValue.Undefined, error);
        ScriptError? thrown = null;
        ScriptResult result = RunTask(() =>
        {
            var meta = new JsObject(null);
            meta.Add("url", url);
            var body = (JsFunction)_realm.Interpreter.RunProgram(program.Code).AsObject;
            var promise = (JsPromise)body.Call(JsValue.Undefined, [meta.AsValue()]).AsObject;
            if (promise.State == PromiseState.Rejected)
            {
                promise.IsHandled = true;
                thrown = ErrorOf(promise.Result, default);
            }
            else if (promise.State == PromiseState.Pending)
            {
                var onRejected = new NativeFunction(
                    _realm,
                    "",
                    1,
                    (_, _, arguments) =>
                    {
                        failed(ErrorOf(arguments[0], default));
                        return JsValue.Undefined;
                    }
                );
                _realm.PerformThen(promise, JsValue.Undefined, onRejected.AsValue(), null);
            }
            return JsValue.Undefined;
        });
        return new ScriptResult(JsValue.Undefined, result.Error ?? thrown);
    }

    // Reads and compiles a script as a task of its own, held to the time and the memory of one: the lexer, the parser, the
    // scope resolver and the compiler count their steps and their nodes on the running task's heap.
    private (ProgramCode? Program, ScriptError? Error) Read(Func<(ProgramCode?, ScriptError?)> read, object? origin)
    {
        ProgramCode? program = null;
        ScriptError? error = null;
        ExceptionDispatchInfo? cancelled = null;
        ScriptResult task = RunTask(() =>
        {
            try
            {
                (program, error) = read();
            }
            catch (ScriptSyntaxException e)
            {
                error = e.ToError();
            }
            catch (OperationCanceledException e)
            {
                cancelled = ExceptionDispatchInfo.Capture(e);
            }
            return JsValue.Undefined;
        });
        cancelled?.Throw();
        return (task.Error is null ? program : null, (task.Error ?? error)?.WithOrigin(origin));
    }

    // An event handler attribute's text as a function of these parameters, its free names looked up in the scope's objects
    // before the globals (HTML §8.1.8.1); or the syntax error that keeps it from being one.
    internal (JsFunction? Function, ScriptError? Error) CompileHandler(
        string source,
        string name,
        IReadOnlyList<string> parameters,
        JsObject[] scope,
        object? origin
    )
    {
        if (StoppedBy is not null)
            return (null, StoppedBy);
        var script = new ScriptSource(source) { Origin = origin, Scope = scope };
        (ProgramCode? code, ScriptError? error) = Read(
            () => (Compiler.Compile(ScriptParser.ParseHandler(source, name, parameters, Limits), script), null),
            origin
        );
        if (code is null)
            return (null, error);
        ScriptResult made = RunTask(() => _realm.Interpreter.RunProgram(code.Code));
        return (made.Value.ObjectOrNull as JsFunction, made.Error);
    }

    /// <summary>
    /// Runs the queued promise jobs until none is left, as one task, then hands each promise that was rejected and still
    /// has no handler to <see cref="ScriptEngineOptions.UnhandledRejection"/>, in the order they were rejected.
    /// </summary>
    /// <returns>The error that ended a job, or null.</returns>
    public ScriptError? RunMicrotasks()
    {
        if (_realm.PendingMicrotasks == 0 && !_realm.HasRejections)
            return null;
        ScriptError? error = _realm.PendingMicrotasks == 0 ? null : RunTask(_realm.DrainMicrotasks).Error;
        foreach (JsValue reason in _realm.TakeUnhandledRejections())
            _unhandledRejection?.Invoke(ErrorOf(reason, default));
        return error;
    }

    // A task: the outermost one sets the deadline and counts the memory; a limit passed inside a nested one ends the
    // outermost.
    internal ScriptResult RunTask(Func<JsValue> body)
    {
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        bool outermost = _tasks++ == 0;
        Heap? outer = null;
        ScriptError? error = null;
        SourcePosition at = default;
        if (outermost)
        {
            _taskStart = _realm.Clock();
            _realm.Interpreter.Deadline = _taskStart + Limits.TaskTimeout;
            outer = _realm.Heap.Enter();
        }
        try
        {
            ScriptResult result = RunBody(body);
            error = result.Error;
            return result;
        }
        catch (ScriptStoppedException e) when (outermost)
        {
            string name = e.Kind == ScriptErrorKind.Timeout ? "TimeoutError" : "RangeError";
            error = Stopped(e.Kind, name, e.Message, e.Position);
            if (e.StopsEngine)
                StoppedBy = error;
            return new ScriptResult(JsValue.Undefined, error);
        }
        catch (Exception e) when (outermost && _containsFaults && IsFault(e, out at))
        {
            error = StoppedBy = Stopped(ScriptErrorKind.Internal, "InternalError", $"{e.GetType().Name}: {e.Message}", at);
            _realm.Console?.Invoke(ScriptConsoleLevel.Error, e.ToString());
            return new ScriptResult(JsValue.Undefined, error);
        }
        finally
        {
            _tasks--;
            if (outermost)
            {
                _realm.Interpreter.Deadline = TimeSpan.MaxValue;
                Heap.Leave(outer);
                if (TaskEnded is { } ended && _realm.Clock() is var now)
                    ended(now, now - _taskStart, error);
            }
        }
    }

    // Read by an exception filter, so before the stack unwinds: where the script was.
    private bool IsFault(Exception exception, out SourcePosition at)
    {
        at = _realm.Interpreter.CurrentPosition;
        return exception is not ScriptStoppedException;
    }

    private static ScriptError Stopped(ScriptErrorKind kind, string name, string message, SourcePosition position)
    {
        (int line, int column) = Locate(position);
        return new ScriptError(kind, name, message, line, column) { Origin = position.Source?.Origin };
    }

    // Apart from RunTask's own handler, because making the error's object can itself pass the memory cap.
    private ScriptResult RunBody(Func<JsValue> body)
    {
        try
        {
            return new ScriptResult(body(), null);
        }
        catch (JsException e)
        {
            return new ScriptResult(JsValue.Undefined, ErrorOf(e));
        }
    }

    // The error a host reports for an exception it caught itself (a job of its own that threw).
    internal ScriptError ErrorOf(JsException exception) => ErrorOf(_realm.Materialize(exception), exception.Position);

    // A thrown or rejected value, placed where its error object was made, else at the fallback.
    private static ScriptError ErrorOf(JsValue value, SourcePosition fallback)
    {
        SourcePosition position = value.ObjectOrNull is JsError { Position.IsKnown: true } error ? error.Position : fallback;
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
        return new ScriptError(ScriptErrorKind.Exception, name, message, line, column)
        {
            Origin = position.Source?.Origin,
            Thrown = value,
        };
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

    /// <summary>
    /// Gets what receives each promise rejection no handler took by the end of <see cref="ScriptEngine.RunMicrotasks"/>,
    /// as the error it was rejected with, or null to drop them.
    /// </summary>
    public Action<ScriptError>? UnhandledRejection { get; init; }

    /// <summary>Gets the time zone of <c>Date</c>'s local time, or null for the system's.</summary>
    public TimeZoneInfo? TimeZone { get; init; }

    /// <summary>Gets the wall clock <c>Date.now</c> and <c>new Date()</c> read, or null for the system's.</summary>
    public Func<DateTimeOffset>? WallClock { get; init; }

    // Null for the process's default.
    internal bool? ContainsFaults { get; init; }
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
