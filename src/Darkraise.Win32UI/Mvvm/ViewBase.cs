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

    private bool _cleanedUp;

    void IView.OnCleanup() => Cleanup();

    /// <summary>
    /// Releases the view: runs <see cref="OnCleanup"/> the first time only, so a navigation host and a host that
    /// composes views by hand can both call it.
    /// </summary>
    public void Cleanup()
    {
        if (_cleanedUp)
            return;
        _cleanedUp = true;
        OnCleanup();
    }

    /// <summary>
    /// Called once when the view is dropped (page navigation, or a host's <see cref="Cleanup"/>).
    /// Override to unsubscribe from view-model and static events, release resources, etc.
    /// </summary>
    protected internal virtual void OnCleanup() { }
}
