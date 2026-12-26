using Darkraise.DependencyInjection;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Automation;

public static class AutomationRegistration
{
    /// <summary>
    /// Registers a TriggerManager as a singleton with the specified options.
    /// </summary>
    public static IServiceRegistry AddTriggerManager(this IServiceRegistry registry, TriggerOptions? options = null)
    {
        registry.AddSingleton(options ?? new TriggerOptions());
        registry.AddSingleton<TriggerManager>(r => new TriggerManager(r.GetRequiredService<TriggerOptions>()));
        return registry;
    }
}
