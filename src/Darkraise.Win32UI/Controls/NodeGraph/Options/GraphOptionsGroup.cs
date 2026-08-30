namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;

/// <summary>
/// Shared change notification for the <see cref="GraphOptions"/> groups. The name of the property
/// that changed travels with the notification because the control maps each one to the side effect
/// its old setter had — and for several properties that side effect is deliberately nothing.
/// A group that simply announced "something changed" could not preserve that distinction.
/// </summary>
public abstract class GraphOptionsGroup
{
    internal Action<string>? Changed { get; set; }

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        Changed?.Invoke(name!);
    }

    /// <summary>
    /// Announce a change a <see cref="Set{T}"/> could not make on its own — a setter that has to
    /// assign several fields before any of them is observed.
    /// </summary>
    protected void Raise(string name) => Changed?.Invoke(name);
}
