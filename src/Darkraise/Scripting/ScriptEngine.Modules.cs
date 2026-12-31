using Darkraise.Scripting.Compiling;
using Darkraise.Scripting.Parsing;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting;

// Modules for a host: loaded through IModuleHost, then run in the host's order. What a load ends with is told on the
// engine's thread, at once when all was there, and maybe while a script runs (IsBusy).
public sealed partial class ScriptEngine
{
    // Loads the module at an address with all it needs and links it (a script element's src). `tag` goes to the host with
    // the request for that text.
    internal void LoadModule(string address, object? tag, Action<ScriptModule?, ModuleFailure?> done)
    {
        if (StoppedBy is { } stopped)
        {
            done(null, new ModuleFailure(stopped, address, IsFetch: false));
            return;
        }
        Load(Loader.Get(address, ModuleType.JavaScript, default, tag), done);
    }

    // The same for a module's text that has no address of its own (a script element's content): `address` is what its
    // imports are resolved against. Without a host, one that imports is refused (ScriptError.IsImport).
    internal void LoadModuleText(string text, string address, object? origin, Action<ScriptModule?, ModuleFailure?> done)
    {
        var entry = new ModuleEntry(address, ModuleType.JavaScript);
        entry.Failure = ReadModule(text, address, origin, entry);
        Load(entry, done);
    }

    internal void LoadModuleText(ScriptCode code, Action<ScriptModule?, ModuleFailure?> done)
    {
        var entry = new ModuleEntry(code.Source.ModuleAddress!, ModuleType.JavaScript);
        entry.Failure = TakeModule(code, entry);
        Load(entry, done);
    }

    // Asks for the text at an address before anything needs it, and for nothing that text names.
    internal void PreloadModule(string address, ModuleType type, object? tag)
    {
        if (StoppedBy is null)
            Loader.Get(address, type, default, tag);
    }

    private ModuleLoader Loader => _realm.Modules ?? throw new InvalidOperationException("The engine has no host for modules.");

    private void Load(ModuleEntry entry, Action<ScriptModule?, ModuleFailure?> done)
    {
        if (_realm.Modules is not { } loader)
        {
            // It imports nothing: its text would have been refused.
            Finish(entry, entry.Failure, done);
            return;
        }
        loader.Load(entry, null, (load, _) => Finish(entry, load.Failure, done));
    }

    private void Finish(ModuleEntry entry, ModuleFailure? failure, Action<ScriptModule?, ModuleFailure?> done)
    {
        if (failure is null)
        {
            ScriptResult linked = RunTask(() =>
            {
                ModuleResolver.Link(_realm, entry.Record!);
                return JsValue.Undefined;
            });
            if (linked.Error is { } error)
                failure = new ModuleFailure(error, null, IsFetch: false);
        }
        done(failure is null ? new ScriptModule(entry.Record!) : null, failure);
    }

    // Runs a loaded module, or gives what an earlier run of it ended with: strict, in a scope of its own, `this` undefined.
    // The result is undefined; `failed` is told of an error after its first await.
    internal ScriptResult RunModule(ScriptModule module, Action<ScriptError> failed)
    {
        ScriptError? thrown = null;
        ScriptResult result = RunTask(() =>
        {
            JsPromise promise = _realm.ModuleEvaluation.Evaluate(module.Record);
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

    // Loads and runs a module's text at once: for an engine without a host, where nothing is waited for.
    internal ScriptResult EvaluateModule(string source, string url, object? origin, Action<ScriptError> failed)
    {
        ScriptResult result = default;
        LoadModuleText(
            source,
            url,
            origin,
            (module, failure) =>
                result = module is null ? new ScriptResult(JsValue.Undefined, failure!.Error) : RunModule(module, failed)
        );
        return result;
    }

    // Reads a text into the entry's module, or gives why it is none, with the error object that imports of it get.
    internal ModuleFailure? ReadModule(string text, string address, object? origin, ModuleEntry entry)
    {
        if (StoppedBy is { } stopped)
            return new ModuleFailure(stopped, address, IsFetch: false);
        var source = new ScriptSource(text) { Origin = origin, ModuleAddress = address };
        ScriptError? error;
        if (entry.Type == ModuleType.Json)
        {
            error = RunTask(() =>
            {
                Heap.StepText(text.Length);
                try
                {
                    entry.Record = new ValueModule(new JsonParser(_realm, text).Parse());
                }
                catch (JsException e)
                {
                    entry.Thrown = _realm.Materialize(e);
                    throw;
                }
                return JsValue.Undefined;
            })
                .Error?.WithOrigin(origin);
        }
        else
        {
            (SourceModule? module, error) = Read<SourceModule>(() => (Compile(source), null), origin);
            entry.Record = module;
        }
        return FailureOf(error, source, entry);
    }

    // The same for a text that was read apart.
    internal ModuleFailure? TakeModule(ScriptCode code, ModuleEntry entry)
    {
        if (StoppedBy is { } stopped)
            return new ModuleFailure(stopped, code.Source.ModuleAddress, IsFetch: false);
        _realm.Heap.Grow(code.Bytes);
        entry.Record = code.Module is { } module ? new SourceModule(module, code.Source) : null;
        return FailureOf(code.Error, code.Source, entry);
    }

    private ModuleFailure? FailureOf(ScriptError? error, ScriptSource source, ModuleEntry entry)
    {
        if (error is null)
            return null;
        if (error.Kind == ScriptErrorKind.Syntax && entry.Type == ModuleType.JavaScript)
        {
            var position = new SourcePosition(source, source.OffsetOf(error.Line, error.Column));
            entry.Thrown = _realm.CreateError(ErrorType.SyntaxError, error.Message, position).AsValue();
        }
        return new ModuleFailure(error, source.ModuleAddress, IsFetch: false);
    }

    private SourceModule Compile(ScriptSource source)
    {
        ModuleCode code = DeepCode.Read(() =>
            Compiler.CompileModule(ScriptParser.ParseModule(source.Text, Limits, CancellationToken.None), source)
        );
        if (_realm.Modules is null && code.Syntax.Requests is [{ } first, ..])
        {
            (int line, int column) = source.Locate(first.Offset);
            const string Refusal = "Modules are not imported, so the module script does not run.";
            throw new ScriptSyntaxException(ScriptErrorKind.Syntax, Refusal, line, column) { IsImport = true };
        }
        return new SourceModule(code, source);
    }
}
