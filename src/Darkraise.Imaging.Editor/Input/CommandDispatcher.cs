// src/Darkraise.Imaging.Editor/Input/CommandDispatcher.cs
namespace Darkraise.Imaging.Editor.Input;

/// <param name="onError">Told when a handler faults. Null discards the fault.</param>
/// <param name="onUnavailable">Told when a registered command is invoked while it cannot run. Null ignores it.</param>
/// <param name="isEnabled">
/// Which ids this dispatcher accepts. <see cref="Register"/> ignores an id it refuses, so every registrar and the
/// host are filtered in one place. Null accepts every id.
/// </param>
public sealed class CommandDispatcher(
    Action<CommandId, Exception>? onError = null,
    Action<CommandId>? onUnavailable = null,
    Func<CommandId, bool>? isEnabled = null
)
{
    private readonly Dictionary<CommandId, (Func<Task> Handler, Func<bool>? CanRun)> _commands = [];

    /// <summary>Binds <paramref name="id"/>. An id the dispatcher's filter refuses is ignored and stays unregistered.</summary>
    public void Register(CommandId id, Func<Task> handler, Func<bool>? canExecute = null)
    {
        if (isEnabled is not null && !isEnabled(id))
            return;
        if (!_commands.TryAdd(id, (handler, canExecute)))
            throw new InvalidOperationException($"Command '{id}' is already registered.");
    }

    /// <summary>Releases the id so a replacement owner can bind it. False when nothing held it.</summary>
    public bool Unregister(CommandId id) => _commands.Remove(id);

    public bool IsRegistered(CommandId id) => _commands.ContainsKey(id);

    public bool CanExecute(CommandId id) => _commands.TryGetValue(id, out var c) && (c.CanRun?.Invoke() ?? true);

    public async Task InvokeAsync(CommandId id)
    {
        if (!_commands.TryGetValue(id, out var c))
            return;
        if (!(c.CanRun?.Invoke() ?? true))
        {
            // v0.32, D75: a refusal that says nothing reads as a broken button.
            onUnavailable?.Invoke(id);
            return;
        }
        try
        {
            await c.Handler().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // The shortcut path discards this Task, so a fault must be surfaced here or it is lost.
            onError?.Invoke(id, ex);
        }
    }
}
