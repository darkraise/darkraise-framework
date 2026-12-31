using System.Globalization;
using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Modules;

[Trait("Category", "Webview")]
public sealed class ModuleLimitTests
{
    // A module that imports the next one, up to the last.
    private static Func<string, string?> Chain(int length) =>
        path =>
        {
            int index = path == "main.js" ? 0 : int.Parse(path.AsSpan(1, path.Length - 4), CultureInfo.InvariantCulture);
            return index + 1 < length
                ? $"import {{ value as next }} from './m{index + 1}.js'; export const value = next + 1; globalThis.value = value;"
                : "export const value = 1;";
        };

    [Fact]
    public void A_long_chain_of_modules_runs()
    {
        ModuleSite site = new(new ModuleTexts(Chain(2000)));
        site.Load("main.js");
        site.Evaluate("console.log(value)");
        Assert.Equal("2000", site.Output);
    }

    [Fact]
    public void An_endless_chain_ends()
    {
        ModuleSite site = new(new ModuleTexts(Chain(int.MaxValue)));
        site.Load("main.js");
        Assert.Equal("not loaded: TypeError: More than 10000 modules are not loaded", site.Output);
        Assert.Equal(10_000, site.Texts.Asked.Count);
    }

    // Each module hands on both exports of the next one, so that the ways to a name double with each.
    [Fact]
    public void A_name_behind_many_stars_is_looked_for_once_in_each_module()
    {
        ModuleSite site = new(
            new ModuleTexts(path =>
                path == "main.js" ? "import { x } from './0.js'; console.log(x)"
                : int.Parse(path.AsSpan(0, path.IndexOf('.', StringComparison.Ordinal)), CultureInfo.InvariantCulture) is var i
                && i < 60
                    ? $"export * from './{i + 1}.js'; export * from './{i + 1}.js?'"
                : "export const x = 1"
            )
        );
        site.Load("main.js");
        Assert.Equal(
            "not loaded: SyntaxError: The requested module './0.js' contains conflicting star exports for name 'x' with the "
                + "previous requested module './60.js?'",
            site.Output
        );
    }

    [Fact]
    public void A_module_past_its_time_is_ended_and_later_imports_say_so()
    {
        TimeSpan now = TimeSpan.Zero;
        List<string> lines = [];
        ModuleTexts texts = new(("loop.js", "for (;;);"), ("main.js", "import './loop.js'"));
        ScriptEngine engine = new(
            new ScriptEngineOptions
            {
                Clock = () => now += TimeSpan.FromMilliseconds(1),
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(50) },
                Console = (_, text) => lines.Add(text),
                ModuleHost = texts,
            }
        );
        ScriptError? error = null;
        engine.LoadModule(
            ModuleTexts.AddressOf("main.js"),
            null,
            (module, _) => error = engine.RunModule(module!, _ => { }).Error
        );
        engine.Evaluate("import('./main.js').catch(e => console.log(e.name, e.message))");
        engine.RunMicrotasks();
        Assert.Equal(ScriptErrorKind.Timeout, error!.Kind);
        Assert.Equal(["RangeError The module was ended while it ran"], lines);
    }

    [Fact]
    public void What_modules_hold_counts_to_the_engines_memory()
    {
        ModuleSite site = new(
            new ModuleTexts(path =>
                path == "main.js"
                    ? "for (let i = 0; ; i++) await import(`./${i}.js`)"
                    : "export const kept = new Array(100000).fill(0)"
            ),
            new ScriptLimits { MaxLiveBytes = 32 << 20, TaskTimeout = TimeSpan.FromMinutes(1) }
        );
        site.Load("main.js");
        Assert.Equal("ended: RangeError: The scripts hold more than 32 MiB", site.Output);
    }

    private static ModuleTexts Held(int modules) =>
        new(path =>
            path.StartsWith("root", StringComparison.Ordinal)
                ? string.Concat(Enumerable.Range(0, modules).Select(i => $"import './m{i}.js';")) + "import './slow.js'"
            : path == "bad.js" ? "import './slow.js'; import 'bare'"
            : "export {}"
        )
        {
            IsHeld = true,
        };

    private static void GiveAll(ModuleSite site)
    {
        while (site.Texts.Waiting.Find(waiting => !waiting.Address.EndsWith("slow.js", StringComparison.Ordinal)) is { } next)
            site.Give(next.Address[ModuleTexts.AddressOf("").Length..]);
    }

    [Fact]
    public void Imports_of_a_module_that_is_loading_wait_for_the_one_load()
    {
        ModuleSite site = new(Held(1000), new ScriptLimits { MaxLiveBytes = 32 << 20, MaxTaskAllocation = 32 << 20 });
        site.Evaluate("n = 0; for (let i = 0; i < 2000; i++) import('./root.js').then(() => n++)");
        GiveAll(site);
        site.Evaluate("for (let i = 0; i < 2000; i++) import('./root.js').then(() => n++)");
        site.Give("slow.js");
        site.Evaluate("console.log(n)");
        Assert.Equal("4000", site.Output);
    }

    [Fact]
    public void What_loads_that_wait_have_met_counts_to_the_engines_memory()
    {
        ModuleSite site = new(Held(1000), new ScriptLimits { MaxLiveBytes = 32 << 20 });
        site.Evaluate("import('./root.js')");
        GiveAll(site);
        site.Evaluate("for (let i = 0; i < 2000; i++) import(`./root.js?${i}`)");
        while (site.Texts.Waiting.Find(waiting => waiting.Address.Contains("root", StringComparison.Ordinal)) is { } next)
            site.Give(next.Address[ModuleTexts.AddressOf("").Length..]);
        site.Evaluate("[]");
        Assert.Equal(ScriptErrorKind.Limit, site.Engine.StoppedBy?.Kind);
    }

    [Fact]
    public void A_load_that_failed_waits_for_nothing_more()
    {
        ModuleSite site = new(Held(0));
        site.Evaluate("import('./bad.js').catch(e => console.log(e.name))");
        GiveAll(site);
        site.Evaluate("n = 0; for (let i = 0; i < 1000; i++) import('./bad.js').catch(() => n++)");
        site.Give("slow.js");
        site.Evaluate("console.log(n)");
        Assert.Equal("TypeError|1000", site.Output);
    }
}
