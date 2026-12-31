namespace Darkraise.Scripting.Runtime;

// import(), import.meta and the making of a module's functions.
internal sealed partial class Realm
{
    private ModuleEvaluation? _moduleEvaluation;

    // Null without a host for modules.
    public ModuleLoader? Modules { get; set; }

    public ModuleEvaluation ModuleEvaluation => _moduleEvaluation ??= new ModuleEvaluation(this);

    // InitializeEnvironment: the module's environment with its functions; its code waits.
    public void InstantiateModule(SourceModule module)
    {
        var body = new ScriptFunction(this, module.Code.Body, null);
        module.Frame = Interpreter.EnterModule(body, ImportMeta(module.Source).AsValue());
        module.Environment = module.Frame.Environment;
    }

    private JsObject ImportMeta(ScriptSource source)
    {
        var meta = new JsObject(null);
        meta.Add("url", source.ModuleAddress!);
        if (Modules is not { } modules)
            return meta;
        var referrer = new ModuleReferrer(source.ModuleAddress, source.Origin);
        var resolve = new NativeFunction(
            this,
            "resolve",
            1,
            (realm, _, arguments) =>
            {
                ModuleAddress address = modules.Resolve(Operations.ToString(realm, Argument(arguments, 0)), referrer);
                return address.Refusal is { } refusal ? throw JsException.Type(refusal) : address.Address!;
            }
        );
        meta.Add("resolve", resolve.AsValue());
        return meta;
    }

    public JsPromise ImportCall(JsValue specifier, JsValue options, ScriptSource source)
    {
        JsPromise promise = NewAsyncPromise();
        try
        {
            string name = Operations.ToString(this, specifier);
            ModuleType type = ImportType(options);
            if (Modules is not { } modules)
                throw RefusedImport(Operations.Shortened(name));
            var referrer = new ModuleReferrer(source.ModuleAddress, source.Origin, IsCall: true);
            ModuleAddress address = modules.Resolve(name, referrer);
            if (address.Refusal is { } refusal)
                throw JsException.Type(refusal);
            modules.Load(modules.Get(address.Address!, type, referrer), promise, ImportLoaded);
        }
        catch (JsException e)
        {
            RejectPromise(promise, Materialize(e));
        }
        return promise;
    }

    // The type that { with: { type } } asks for.
    private static ModuleType ImportType(JsValue options)
    {
        if (options.IsUndefined)
            return ModuleType.JavaScript;
        if (options.ObjectOrNull is not { } given)
            throw JsException.Type("The second argument to import() must be an object");
        JsValue with = given.Get("with");
        if (with.IsUndefined)
            return ModuleType.JavaScript;
        if (with.ObjectOrNull is not { } attributes)
            throw JsException.Type("The 'with' option must be an object");
        string? type = null;
        string? unknown = null;
        bool isText = true;
        List<PropertyKey> keys = [];
        attributes.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (key.IsSymbol || !attributes.TryGetOwnProperty(key, out PropertyDescriptor own) || !own.Enumerable)
                continue;
            JsValue value = attributes.Get(key);
            isText &= value.IsString;
            if (key.Name == "type")
                type = value.IsString ? value.AsStringUnchecked : null;
            else
                unknown ??= key.Name;
        }
        if (!isText)
            throw JsException.Type("Import attribute value must be a string");
        if (unknown is not null)
            throw JsException.Type($"Invalid attribute key \"{Operations.Shortened(unknown)}\".");
        return ModuleLoader.TypeOf(type, out ModuleType result) is { } refusal ? throw JsException.Type(refusal) : result;
    }

    // Without a host no module is loaded, with Chrome's messages.
    private static JsException RefusedImport(string name)
    {
        bool isPath = name.StartsWith('/') || name.StartsWith("./", StringComparison.Ordinal);
        isPath |= name.StartsWith("../", StringComparison.Ordinal) || Uri.TryCreate(name, UriKind.Absolute, out _);
        return JsException.Type(
            isPath ? $"Failed to fetch dynamically imported module: {name}" : $"Failed to resolve module specifier '{name}'"
        );
    }

    // What an import() asked for is there or failed; its promise's reactions run as microtasks.
    private void ImportLoaded(ModuleGraphLoad load, JsPromise? asked)
    {
        JsPromise promise = asked!;
        if (load.Failure is null)
        {
            Enqueue(new ImportJob(load.Root.Record!, promise));
            return;
        }
        JsValue reason = load.Thrown;
        if (load.Failure.IsFetch || reason.IsUndefined)
        {
            string message = $"Failed to fetch dynamically imported module: {load.Root.Address}";
            reason = CreateError(ErrorType.TypeError, message, Interpreter.CurrentPosition).AsValue();
        }
        RejectPromise(promise, reason);
    }

    // Links and runs a loaded module for an import().
    private sealed class ImportJob(ModuleRecord module, JsPromise promise) : Microtask(Bytes)
    {
        private const int Bytes = 48;

        public override void Run(Realm realm)
        {
            JsPromise? evaluation = null;
            JsException? thrown = null;
            try
            {
                ModuleResolver.Link(realm, module);
                evaluation = realm.ModuleEvaluation.Evaluate(module);
            }
            catch (JsException e)
            {
                thrown = e;
            }
            if (evaluation is null)
            {
                realm.RejectPromise(promise, realm.Materialize(thrown!));
                return;
            }
            realm.PerformThen(
                evaluation,
                new ModuleReaction(realm, ModuleReactionKind.Namespace) { Module = module, Promise = promise }.AsValue(),
                new ModuleReaction(realm, ModuleReactionKind.Refused) { Module = module, Promise = promise }.AsValue(),
                null
            );
        }

        internal override void Trace(HeapTracer tracer)
        {
            tracer.Add(Bytes);
            tracer.Visit(module);
            tracer.Visit(promise);
        }
    }
}
