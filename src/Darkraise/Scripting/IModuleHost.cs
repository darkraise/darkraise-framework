namespace Darkraise.Scripting;

/// <summary>
/// What a host gives so that scripts and modules can import others (<see cref="ScriptEngineOptions.ModuleHost"/>): the
/// address a specifier stands for, and later the text at an address. The engine keeps one module for each address and
/// type, asks for each once, reads and links them, and tells the host nothing of their order.
/// </summary>
/// <remarks>
/// Both calls come on the thread that runs the engine, often in the middle of a script, and neither may block. Without a
/// host, a module that imports is refused and each <c>import()</c> is rejected.
/// </remarks>
internal interface IModuleHost
{
    // Must give the same address each time it is asked the same.
    ModuleAddress Resolve(string specifier, ModuleReferrer referrer);

    // Answered by Complete or Fail of the request, now or later, on the engine's thread.
    void Fetch(ModuleRequest request);
}

/// <summary>
/// Where an import stands. <paramref name="Address"/> is that of the module whose text holds it, null in a classic script or
/// a handler; <paramref name="Origin"/> is what the host gave the engine with the script's or the module's text, and
/// <paramref name="IsCall"/> says that it is an <c>import()</c>, for the words of a refusal.
/// </summary>
internal readonly record struct ModuleReferrer(string? Address, object? Origin, bool IsCall = false);

/// <summary>The address a specifier stands for, or the text of the <c>TypeError</c> that says why there is none.</summary>
internal readonly record struct ModuleAddress(string? Address, string? Refusal)
{
    public static ModuleAddress At(string address) => new(address, null);

    public static ModuleAddress Refused(string message) => new(null, message);
}

/// <summary>What the text at an address is read as.</summary>
internal enum ModuleType
{
    JavaScript,
    Json,
}

/// <summary>
/// A failure to load a module or one it needs: the error for the report, the address of the file that failed when that is
/// known, and whether the host never gave its text.
/// </summary>
internal sealed record ModuleFailure(ScriptError Error, string? Address, bool IsFetch);
