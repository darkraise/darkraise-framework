using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Modules;

// A site of modules: the text at each path of https://site.test/, given at once or, when the site is held, one by one.
internal sealed class ModuleTexts(Func<string, string?> textAt) : IModuleHost
{
    private const string Site = "https://site.test/";

    public ModuleTexts(params (string Path, string Text)[] texts)
        : this(path => texts.FirstOrDefault(text => text.Path == path).Text) { }

    // The paths in the order they were asked for.
    public List<string> Asked { get; } = [];

    public List<ModuleRequest> Waiting { get; } = [];

    public bool IsHeld { get; init; }

    public static string AddressOf(string path) => Site + path;

    public ModuleAddress Resolve(string specifier, ModuleReferrer referrer)
    {
        bool isRelative = specifier is ['/', ..] or ['.', '/', ..] or ['.', '.', '/', ..];
        if (!isRelative && !specifier.Contains("://"))
            return ModuleAddress.Refused($"Failed to resolve module specifier \"{specifier}\"");
        return ModuleAddress.At(
            new Uri(new Uri(referrer.Address ?? AddressOf(referrer.Origin as string ?? "")), specifier).AbsoluteUri
        );
    }

    public void Fetch(ModuleRequest request)
    {
        Asked.Add(request.Address[Site.Length..] + (request.Type == ModuleType.Json ? " (json)" : ""));
        if (IsHeld)
            Waiting.Add(request);
        else
            Answer(request);
    }

    // Answers the request for a path that waits.
    public void Give(string path)
    {
        ModuleRequest request = Waiting.Single(waiting => waiting.Address == AddressOf(path));
        Waiting.Remove(request);
        Answer(request);
    }

    private void Answer(ModuleRequest request)
    {
        string path = request.Address[Site.Length..];
        if (textAt(path) is { } text)
            request.Complete(text, origin: path);
        else
            request.Fail($"{path} is not there");
    }
}

// Runs a site's main.js and reads what the modules printed: one line for each call of console.log.
internal sealed class ModuleSite
{
    public ModuleSite(ModuleTexts texts, ScriptLimits? limits = null)
    {
        Texts = texts;
        Engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = limits ?? new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1) },
                Console = (_, text) => Lines.Add(text),
                UnhandledRejection = error => Lines.Add($"unhandled: {error.Name}: {error.Message}"),
                ModuleHost = texts,
            }
        );
    }

    public ModuleTexts Texts { get; }

    public ScriptEngine Engine { get; }

    public List<string> Lines { get; } = [];

    public ModuleFailure? Failure { get; private set; }

    public string Output => string.Join("|", Lines);

    public static string Run(params (string Path, string Text)[] texts)
    {
        ModuleSite site = new(new ModuleTexts(texts));
        site.Load("main.js");
        return site.Output;
    }

    // Loads a module and runs it once it is there, with the promise jobs after it.
    public void Load(string path)
    {
        Engine.LoadModule(
            ModuleTexts.AddressOf(path),
            null,
            (module, failure) =>
            {
                Failure = failure;
                if (module is null)
                    Lines.Add($"not loaded: {failure!.Error.Name}: {failure.Error.Message}");
                else if (Engine.RunModule(module, Late).Error is { } error)
                    Lines.Add($"uncaught: {error.Name}: {error.Message}");
            }
        );
        RunJobs();
    }

    public void Evaluate(string script)
    {
        if (Engine.Evaluate(script).Error is { } error)
            Lines.Add($"uncaught: {error.Name}: {error.Message}");
        RunJobs();
    }

    public void Give(string path)
    {
        Texts.Give(path);
        RunJobs();
    }

    public void RunJobs()
    {
        if (Engine.RunMicrotasks() is { } error)
            Lines.Add($"ended: {error.Name}: {error.Message}");
    }

    private void Late(ScriptError error) => Lines.Add($"late: {error.Name}: {error.Message}");
}
