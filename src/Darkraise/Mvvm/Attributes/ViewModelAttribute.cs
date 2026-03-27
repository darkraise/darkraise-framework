using Darkraise.DependencyInjection;

namespace Darkraise.Mvvm.Attributes;

/// <summary>
/// Attribute to mark a class as a ViewModel with specific DI lifetime.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public class ViewModelAttribute(ServiceLifetime lifetime, bool isRoot = false) : Attribute
{
    /// <summary>
    /// Gets the service lifetime for this ViewModel.
    /// </summary>
    public ServiceLifetime Lifetime { get; private set; } = lifetime;

    /// <summary>
    /// Gets or sets whether this is the root ViewModel.
    /// </summary>
    public bool IsRoot { get; protected set; } = isRoot;

    /// <summary>
    /// Gets or sets the registration order for this ViewModel.
    /// </summary>
    public int Order { get; set; } = 9999;
}

/// <summary>
/// Marks a ViewModel as a singleton.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class SingletonViewModelAttribute : ViewModelAttribute
{
    /// <summary>
    /// Creates a new SingletonViewModelAttribute.
    /// </summary>
    public SingletonViewModelAttribute()
        : base(ServiceLifetime.Singleton) { }
}

/// <summary>
/// Marks a ViewModel as transient (new instance per request).
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class TransientViewModelAttribute : ViewModelAttribute
{
    /// <summary>
    /// Creates a new TransientViewModelAttribute.
    /// </summary>
    public TransientViewModelAttribute()
        : base(ServiceLifetime.Transient) { }
}

/// <summary>
/// Marks a ViewModel as scoped (one per scope).
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class ScopedViewModelAttribute : ViewModelAttribute
{
    /// <summary>
    /// Creates a new ScopedViewModelAttribute.
    /// </summary>
    public ScopedViewModelAttribute()
        : base(ServiceLifetime.Scoped) { }
}
