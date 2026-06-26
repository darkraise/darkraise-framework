namespace Darkraise.Win32UI.Mvvm;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;

/// <summary>
/// Base class for all Win32UI views. Each View builds a control tree for its ViewModel.
/// </summary>
public abstract class ViewBase<TViewModel> : IView
    where TViewModel : DarkraiseScreen
{
    public TViewModel ViewModel { get; private set; } = null!;
    public Control Root { get; private set; } = null!;

    /// <summary>
    /// Build the control tree for this view. Called once during initialization.
    /// </summary>
    protected abstract Control BuildView(TViewModel vm);

    /// <summary>
    /// Called by the framework to initialize the view with its ViewModel.
    /// </summary>
    internal void Initialize(TViewModel vm)
    {
        ViewModel = vm;
        Root = BuildView(vm);
    }

    void IView.OnCleanup() => OnCleanup();

    /// <summary>
    /// Called when the view's Root control is disposed (e.g., on page navigation).
    /// Override to unsubscribe from static events, release resources, etc.
    /// </summary>
    internal virtual void OnCleanup() { }
}
