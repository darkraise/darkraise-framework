using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Editor.Mvvm;

/// <summary>
/// Change-notification base for every app view-model. Darkraise.Win32UI ships no view-model base —
/// its DRAML binding consumes plain <see cref="INotifyPropertyChanged"/> — and the Darkraise.WpfEx
/// bases are off-limits: the app references only Darkraise.Win32UI.
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
