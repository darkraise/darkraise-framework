namespace Darkraise.Mvvm.Attributes;

/// <summary>
/// Marks a ViewModel as the root (main) ViewModel for the application.
/// The root ViewModel is displayed when the application starts.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public class RootViewModelAttribute : SingletonViewModelAttribute
{
    /// <summary>
    /// Creates a new RootViewModelAttribute.
    /// </summary>
    public RootViewModelAttribute()
    {
        IsRoot = true;
    }
}
