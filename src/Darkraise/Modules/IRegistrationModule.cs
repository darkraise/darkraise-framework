using Darkraise.DependencyInjection;

namespace Darkraise.Modules;

/// <summary>
/// Represents a self-contained registration module that can wire up a cohesive set
/// of services into an <see cref="IServiceRegistry"/>.
/// </summary>
public interface IRegistrationModule
{
    /// <summary>
    /// Registers the services provided by this module into the given <paramref name="registry"/>.
    /// </summary>
    /// <param name="registry">The service registry to populate.</param>
    void Register(IServiceRegistry registry);
}
