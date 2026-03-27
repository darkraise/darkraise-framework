using Darkraise.Mvvm.Attributes;

namespace Darkraise.WpfEx;

/// <summary>
/// Attribute to mark a ViewModel as an editor with a display name.
/// </summary>
public class EditorAttribute(string modelDisplayName) : TransientViewModelAttribute
{
    /// <summary>
    /// Gets the display name for the model.
    /// </summary>
    public string ModelDisplayName { get; } = modelDisplayName;
}
