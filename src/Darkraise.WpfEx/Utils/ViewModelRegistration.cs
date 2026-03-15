using Darkraise.DependencyInjection;

namespace Darkraise.WpfEx;

/// <summary>
/// Represents a ViewModel registration for dependency injection.
/// </summary>
internal class ViewModelRegistration(Type viewModelType)
{
    /// <summary>
    /// Gets or sets the service lifetime for this ViewModel.
    /// </summary>
    public ServiceLifetime ServiceLifetime { get; set; }

    /// <summary>
    /// Gets or sets the ViewModel type.
    /// </summary>
    public Type ViewModelType { get; set; } = viewModelType;

    /// <summary>
    /// Gets or sets whether this is the root ViewModel.
    /// </summary>
    public bool IsRoot { get; set; }
}
