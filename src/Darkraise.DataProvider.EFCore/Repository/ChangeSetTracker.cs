using Darkraise.DataProvider.Interceptor.Arguments;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// Tracks entity changes using EF Core ChangeTracker.
/// </summary>
public class ChangeSetTracker : IDisposable
{
    private readonly ChangeTracker? _changeTracker;
    private readonly ChangeSetBuilder _builder;

    private readonly Action? _onDisposed;
    private bool _isDisposed = false;
    private readonly Stack<ChangeSetBuilder> _builderStack = new();

    public ChangeSetTracker(ChangeTracker changeTracker)
    {
        _changeTracker = changeTracker;

        _builder = new ChangeSetBuilder();
        foreach (var e in changeTracker.Entries())
        {
            _builder.Push(e);
        }

        _builderStack.Push(_builder);

        _changeTracker.Tracked += OnTrack;
        _changeTracker.StateChanged += OnStateChanged;
    }

    private ChangeSetTracker(Stack<ChangeSetBuilder> stackBuilder, Action onDisposed)
    {
        _builderStack = stackBuilder;
        _builder = stackBuilder.Peek();
        _onDisposed = onDisposed;
    }

    public ChangeSetTracker NewScope()
    {
        _builderStack.Push(_builder.NewScope());

        return new ChangeSetTracker(_builderStack, () => _builder.Merge(_builderStack.Pop()));
    }

    public bool HasChange => _builder.HasChange;

    public ChangeSet? GetChanges()
    {
        return _builder.HasChange ? _builder.Build() : null;
    }

    private void OnTrack(object? sender, EntityTrackedEventArgs e)
    {
        _builderStack.Peek().Push(e.Entry);
    }

    private void OnStateChanged(object? sender, EntityStateChangedEventArgs e)
    {
        _builderStack.Peek().Push(e.Entry);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;

        if (_changeTracker != null)
        {
            _changeTracker.Tracked -= OnTrack;
            _changeTracker.StateChanged -= OnStateChanged;
        }

        _onDisposed?.Invoke();
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
