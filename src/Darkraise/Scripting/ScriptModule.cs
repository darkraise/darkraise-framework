using Darkraise.Scripting.Runtime;

namespace Darkraise.Scripting;

/// <summary>A module that is loaded and linked with all it needs, for <see cref="ScriptEngine.RunModule"/>.</summary>
internal sealed class ScriptModule
{
    internal ScriptModule(ModuleRecord record) => Record = record;

    internal ModuleRecord Record { get; }
}

/// <summary>The engine asks its host for the text at an address, and takes the first answer.</summary>
internal sealed class ModuleRequest
{
    private readonly ModuleLoader _loader;
    private readonly ModuleEntry _entry;

    internal ModuleRequest(ModuleLoader loader, ModuleEntry entry, ModuleReferrer referrer, object? tag)
    {
        _loader = loader;
        _entry = entry;
        Referrer = referrer;
        Tag = tag;
    }

    public string Address => _entry.Address;

    public ModuleType Type => _entry.Type;

    // The first import that asked, or nothing when the host itself did.
    public ModuleReferrer Referrer { get; }

    // What the host gave LoadModule or PreloadModule, for the module it named there and no other.
    public object? Tag { get; }

    // The text, the address it came from in the end (import.meta.url, and what its own specifiers are resolved against)
    // and what its errors name as their origin. After it the host runs the microtasks, unless a script runs.
    public void Complete(string text, string? address = null, object? origin = null) =>
        ModuleLoader.Complete(_entry, () => _loader.Engine.ReadModule(text, address ?? _entry.Address, origin, _entry));

    // The same for a JavaScript module's text that was read apart.
    public void Complete(ScriptCode code) => ModuleLoader.Complete(_entry, () => _loader.Engine.TakeModule(code, _entry));

    // Why there is no text, for the report: a script learns the address alone.
    public void Fail(string message) => ModuleLoader.Fail(_entry, message);
}
