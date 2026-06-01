using System.Collections.Concurrent;
using Darkraise.DependencyInjection;
using Darkraise.Telegram.Models;
using Darkraise.Telegram.Polling;

namespace Darkraise.Telegram.Commands;

public sealed class CommandDispatcher : IUpdateHandler
{
    private readonly ConcurrentDictionary<string, ICommandHandler> _handlers = new(StringComparer.OrdinalIgnoreCase);
    private Func<ITelegramBotClient, Update, CancellationToken, Task>? _unhandledCallback;

    /// <summary>
    /// Creates a <see cref="CommandDispatcher"/> with no pre-registered handlers.
    /// Handlers can be added via <see cref="AddCommand"/>.
    /// </summary>
    public CommandDispatcher() { }

    /// <summary>
    /// Creates a <see cref="CommandDispatcher"/> that resolves and wires all registered
    /// <see cref="ICommandHandler"/> instances from the provided <paramref name="resolver"/>.
    /// Handlers are expected to be registered as keyed services using the command name as the key.
    /// </summary>
    public CommandDispatcher(IServiceResolver resolver, IEnumerable<string> commandKeys)
    {
        foreach (var key in commandKeys)
        {
            var handler = resolver.GetKeyedService<ICommandHandler>(key);
            if (handler is not null)
                _handlers[handler.Command.TrimStart('/')] = handler;
        }
    }

    public CommandDispatcher AddCommand(ICommandHandler handler)
    {
        _handlers[handler.Command.TrimStart('/')] = handler;
        return this;
    }

    public CommandDispatcher OnUnhandled(Func<ITelegramBotClient, Update, CancellationToken, Task> callback)
    {
        _unhandledCallback = callback;
        return this;
    }

    public async Task HandleUpdateAsync(ITelegramBotClient client, Update update, CancellationToken cancellationToken)
    {
        var message = update.Message;
        if (message?.Text is null || message.Entities is null)
        {
            if (_unhandledCallback is not null)
                await _unhandledCallback(client, update, cancellationToken);
            return;
        }

        var commandEntity = message.Entities.FirstOrDefault(e => e.Type == "bot_command" && e.Offset == 0);
        if (commandEntity is null)
        {
            if (_unhandledCallback is not null)
                await _unhandledCallback(client, update, cancellationToken);
            return;
        }

        var fullCommand = message.Text.Substring(commandEntity.Offset, commandEntity.Length);
        var commandName = fullCommand.TrimStart('/');

        // Strip @botname suffix if present
        var atIndex = commandName.IndexOf('@');
        if (atIndex >= 0)
            commandName = commandName[..atIndex];

        var arguments =
            message.Text.Length > commandEntity.Length
                ? message.Text[(commandEntity.Offset + commandEntity.Length)..].TrimStart()
                : "";

        if (_handlers.TryGetValue(commandName, out var handler))
        {
            var context = new CommandContext(client, message, commandName, arguments);
            await handler.HandleAsync(context, cancellationToken);
        }
        else if (_unhandledCallback is not null)
        {
            await _unhandledCallback(client, update, cancellationToken);
        }
    }

    public Task HandleErrorAsync(ITelegramBotClient client, Exception exception, CancellationToken cancellationToken)
    {
        System.Diagnostics.Debug.WriteLine($"Unhandled command error: {exception}");
        return Task.CompletedTask;
    }
}
