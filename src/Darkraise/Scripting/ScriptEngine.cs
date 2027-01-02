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
public sealed partial class ScriptEngine
{
    // What the text of an error shows of a value, and how far up its prototypes a name is looked for.
    private const int MaxDescribedText = 100_000;
    private const int MaxDescribedBits = 10_000;
    private const int MaxDescribedLevels = 1000;

    // What a script rejects beyond this in one checkpoint is told to nobody: each is told outside any task.
    private const int MaxToldRejections = 1000;

    private readonly Realm _realm;
    private readonly Action<ScriptError>? _unhandledRejection;
    private readonly bool _containsFaults;
    private readonly Agent _agent;

    /// <summary>Creates an engine with a fresh global environment.</summary>
    public ScriptEngine(ScriptEngineOptions? options = null)
        : this(options, null) { }

    // An engine whose scripts share objects with those of another: what they do counts as its, for every limit.
    internal ScriptEngine(ScriptEngineOptions? options, ScriptEngine? sibling)
    {
        options ??= new ScriptEngineOptions();
        Limits = sibling?.Limits ?? options.Limits;
        Func<TimeSpan> clock = sibling?._realm.Clock ?? options.Clock ?? StopwatchClock();
        _realm = new Realm(Limits, clock, options.Console, options.CodeFromText, sibling?._realm)
        {
            OriginOfUnasked = options.OriginOfUnasked,
            CodeFromTrustedText = options.CodeFromTrustedText ?? options.CodeFromText,
        };
        _agent = _realm.Agent;
        _unhandledRejection = options.UnhandledRejection;
        _containsFaults = options.ContainsFaults ?? ContainsFaultsByDefault;
        _realm.TimeZone = options.TimeZone ?? TimeZoneInfo.Local;
        if (options.WallClock is { } wallClock)
            _realm.WallClock = wallClock;
        if (options.ModuleHost is { } modules)
            _realm.Modules = new ModuleLoader(this, _realm, modules);
    }

    /// <summary>Gets the caps scripts are held to.</summary>
    public ScriptLimits Limits { get; }

    /// <summary>
    /// Gets the error that stopped the engine for good, because its scripts held more than
    /// <see cref="ScriptLimits.MaxLiveBytes"/> or a fault that is no script's ended one, or null while it runs scripts.
    /// Every later task gives this error.
    /// </summary>
    public ScriptError? StoppedBy
    {
        get => _agent.StoppedBy;
        private set => _agent.StoppedBy = value;
    }

    internal Realm Realm => _realm;

    // Whether an exception that is no script's ends the task and the engine. The tests' processes turn it off, so that
    // such an exception, a fault of ours, reaches the test that met it.
    internal static bool ContainsFaultsByDefault { get; set; } = true;

    // Told, once an outermost task has ended, when it did, how long it ran (the time in a dialog left out) and what ended it.
    internal Action<TimeSpan, TimeSpan, ScriptError?>? TaskEnded { get; set; }

    // Whether a task is running, whatever called us from it.
    internal bool IsBusy => _agent.Tasks > 0;

    // Its page is gone, and another's scripts of the same agent go on.
    internal void LeaveAgent() => _agent.Leave(_realm);

    // Runs nothing more.
    internal void Stop(ScriptError error) => StoppedBy ??= error;

    // The running task waited this long in a dialog of the host: it counts neither for its deadline nor for its time.
    internal void Exclude(TimeSpan time)
    {
        if (_agent.Tasks == 0)
            return;
        _agent.TaskStart += time;
        _agent.Deadline += time;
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
        EvaluateScript(source, null, hasValue: true, cancellationToken);

    // A script the host found somewhere: its errors carry the origin (ScriptError.Origin). It gives no value.
    internal ScriptResult EvaluateScript(string source, object? origin, CancellationToken cancellationToken = default) =>
        EvaluateScript(source, origin, hasValue: false, cancellationToken);

    private ScriptResult EvaluateScript(string source, object? origin, bool hasValue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        return EvaluateScript(new ScriptSource(source) { Origin = origin }, hasValue, cancellationToken);
    }

    // Runs a text of a script as a script of its own, in the name of the one that gave it.
    internal ScriptResult EvaluateText(JsValue text, object? origin)
    {
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        string source = text.AsStringUnchecked;
        ScriptResult result = EvaluateScript(
            new ScriptSource(source) { Origin = origin, IsMade = true },
            hasValue: false,
            CancellationToken.None
        );
        return result.Error is { Kind: ScriptErrorKind.Syntax } error
            ? new ScriptResult(
                JsValue.Undefined,
                new ScriptError(error.Kind, error.Name, error.Message, error.Line, error.Column)
                {
                    Origin = origin,
                    IsInMadeCode = true,
                }
            )
            : result;
    }

    private ScriptResult EvaluateScript(ScriptSource script, bool hasValue, CancellationToken cancellationToken)
    {
        (ProgramCode? program, ScriptError? error) = Read<ProgramCode>(
            () =>
            {
                ParseResult parsed = ScriptParser.Parse(script.Text, Limits, cancellationToken);
                if (parsed.Error is { } syntaxError)
                    return (null, syntaxError);
                return (Compiler.Compile(parsed.Program!, script, hasValue), null);
            },
            script.Origin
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

    // Reads and compiles a script as a task of its own, held to the time and the memory of one: the lexer, the parser, the
    // scope resolver and the compiler count their steps and their nodes on the running task's heap.
    private (T? Program, ScriptError? Error) Read<T>(Func<(T?, ScriptError?)> read, object? origin)
        where T : class
    {
        T? program = null;
        ScriptError? error = null;
        ExceptionDispatchInfo? cancelled = null;
        ScriptResult task = RunTask(() =>
        {
            try
            {
                (program, error) = DeepCode.Read(read);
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
        (ProgramCode? code, ScriptError? error) = Read<ProgramCode>(
            () => (Compiler.Compile(ScriptParser.ParseHandler(source, name, parameters, Limits), script, hasValue: true), null),
            origin
        );
        if (code is null)
            return (null, error);
        ScriptResult made = RunTask(() => _realm.Interpreter.RunProgram(code.Code));
        return (made.Value.ObjectOrNull as JsFunction, made.Error);
    }

    // Takes the place of the option of the same purpose, for a host that shows the promise to its scripts.
    internal Action<JsPromise, ScriptError>? Rejected
    {
        get => _realm.ToldRejected;
        set => _realm.ToldRejected = value;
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
        foreach ((Realm realm, JsPromise promise) in _realm.TakeUnhandledRejections(MaxToldRejections))
        {
            ScriptError reason = ErrorOf(promise.Result, default);
            if (realm.ToldRejected is { } told)
                told(promise, reason);
            else
                _unhandledRejection?.Invoke(reason);
        }
        return error;
    }

    // How long the task that begins may run, for a host that gives some more than the limits say.
    internal Func<TimeSpan>? TaskTime { get; init; }

    // A task: the outermost one sets the deadline and counts the memory; a limit passed inside a nested one ends the
    // outermost.
    internal ScriptResult RunTask(Func<JsValue> body)
    {
        if (StoppedBy is not null)
            return new ScriptResult(JsValue.Undefined, StoppedBy);
        bool outermost = _agent.Tasks++ == 0;
        Heap? outer = null;
        ScriptError? error = null;
        SourcePosition at = default;
        if (outermost)
        {
            _agent.TaskStart = _realm.Clock();
            TimeSpan given = TaskTime?.Invoke() ?? Limits.TaskTimeout;
            _agent.TaskTime = given;
            _agent.Deadline = _agent.TaskStart + given;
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
        catch (OutOfMemoryException e) when (outermost && IsFault(e, out at))
        {
            // What the task held is free again, but what it was changing may be half done.
            error = StoppedBy = Stopped(ScriptErrorKind.Limit, "RangeError", "The system has no more memory for the scripts", at);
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
            _agent.Tasks--;
            if (outermost)
            {
                _agent.Deadline = TimeSpan.MaxValue;
                Heap.Leave(outer);
                if (TaskEnded is { } ended && _realm.Clock() is var now)
                    ended(now, now - _agent.TaskStart, error);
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
        return new ScriptError(kind, name, message, line, column)
        {
            Origin = position.Source?.Origin,
            IsInMadeCode = position.Source?.IsMade == true,
        };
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

    // The error a host reports of what the running script asks for, placed there.
    internal ScriptError ErrorHere(JsException exception) =>
        ErrorOf(_realm.Materialize(exception), _realm.Interpreter.CurrentPosition);

    // Where the running script is, told without making an object.
    internal ScriptError PlaceHere => ErrorOf(JsValue.Undefined, _realm.Interpreter.CurrentPosition);

    // The error a host reports for an exception it caught itself (a job of its own that threw).
    internal ScriptError ErrorOf(JsException exception) => ErrorOf(_realm.Materialize(exception), exception.Position);

    // A thrown or rejected value, placed where its error object was made, else at the fallback. It also describes values
    // outside any task, so it runs no script, never throws and is quick whatever the value is.
    internal static ScriptError ErrorOf(JsValue value, SourcePosition fallback)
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
            message = PrimitiveText(value);
        return new ScriptError(ScriptErrorKind.Exception, name, message, line, column)
        {
            Origin = position.Source?.Origin,
            IsInMadeCode = position.Source?.IsMade == true,
            Thrown = value,
        };
    }

    // A string data property, as the objects' own maps hold it: a proxy and what is behind it are not asked.
    private static string? DataString(JsObject obj, string name)
    {
        int levels = 0;
        for (JsObject? o = obj; o is { IsProxy: false } && levels++ < MaxDescribedLevels; o = o.Prototype)
        {
            if (o.TryGetStored(name, out PropertyDescriptor descriptor))
                return !descriptor.IsAccessor && descriptor.Value.IsString ? PrimitiveText(descriptor.Value) : null;
        }
        return null;
    }

    private static string PrimitiveText(JsValue value)
    {
        switch (value.Tag)
        {
            // Joining the parts of a text no script has read takes its whole length again.
            case JsTag.String when value.StringLength > MaxDescribedText && value.Ref is not string:
                return $"(a string of {value.StringLength} characters)";
            case JsTag.String:
                return Cut(value.AsStringUnchecked);
            case JsTag.Symbol when value.Ref is JsSymbol { Description: { Length: > MaxDescribedText } description }:
                return $"Symbol({Cut(description)})";
            case JsTag.BigInt when value.AsBigInt.GetBitLength() > MaxDescribedBits:
                return "(a BigInt)";
            default:
                return value.ToString();
        }

        static string Cut(string text) => text.Length <= MaxDescribedText ? text : $"{text.AsSpan(0, MaxDescribedText)}…";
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

    // What modules are loaded through; null refuses every import.
    internal IModuleHost? ModuleHost { get; init; }

    // Asked each time a script makes code from a text (eval, new Function), for what refuses it; null refuses every text.
    internal TextCodeRule? CodeFromText { get; init; }

    // The same for a text that the page vouched for (JsTrustedCode); CodeFromText is asked where this is null.
    internal TextCodeRule? CodeFromTrustedText { get; init; }

    // The origin (ScriptError.Origin) of code that a text becomes while no script runs: a timer that calls eval itself.
    internal object? OriginOfUnasked { get; init; }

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
