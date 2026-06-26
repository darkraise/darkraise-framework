namespace Darkraise.Win32UI.Mvvm;

/// <summary>
/// Non-generic surface for a Win32UI view, so navigation hosts can invoke teardown without
/// knowing the view's ViewModel type. Implemented by <see cref="ViewBase{TViewModel}"/>.
/// </summary>
internal interface IView
{
    /// <summary>Release view-held resources (static event handlers, caches) before the view is dropped.</summary>
    void OnCleanup();
}
