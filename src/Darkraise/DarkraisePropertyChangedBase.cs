using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Darkraise;

/// <summary>
/// Base class implementing INotifyPropertyChanged with helper methods.
/// </summary>
public abstract class DarkraisePropertyChangedBase : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Raises the PropertyChanged event.
    /// </summary>
    /// <param name="propertyName">The name of the property that changed.</param>
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Sets a field value and raises PropertyChanged if the value changed.
    /// </summary>
    /// <typeparam name="T">The field type.</typeparam>
    /// <param name="member">Reference to the backing field.</param>
    /// <param name="value">The new value.</param>
    /// <param name="propertyName">The property name (auto-filled by compiler).</param>
    /// <returns>True if the value was changed, false otherwise.</returns>
    protected virtual bool Set<T>(ref T member, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(member, value))
        {
            return false;
        }

        member = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
