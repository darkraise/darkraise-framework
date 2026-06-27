using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Telegram.Commands;
using Darkraise.Telegram.Polling;

namespace Darkraise.Telegram;

public static class TelegramRegistration
{
    // Internal tracking key used to accumulate registered command names so the
    // CommandDispatcher factory can resolve them at build time.
    private const string CommandKeysRegistryKey = "__telegram_command_keys__";

    public static IServiceRegistry AddTelegramBot(this IServiceRegistry registry, Action<TelegramBotOptions> configure)
    {
        registry.AddSingleton<ITelegramBotClient>(r =>
        {
            var options = new TelegramBotOptions();
            configure(options);
            return new TelegramBotClient(options);
        });
        return registry;
    }

    public static IServiceRegistry AddTelegramBot(this IServiceRegistry registry, string botToken)
    {
        registry.AddSingleton<ITelegramBotClient>(r => new TelegramBotClient(botToken));
        return registry;
    }

    public static IServiceRegistry AddTelegramPolling(
        this IServiceRegistry registry,
        Action<PollingOptions>? configurePolling = null
    )
    {
        registry.AddSingleton<IUpdateHandler>(r =>
        {
            var dispatcher = new CommandDispatcher();

            // Resolve all handlers that were registered as keyed services.
            // Each AddTelegramCommand<T> call registers the handler under its command name as the key.
            var keysHolder = r.GetService<CommandKeysHolder>();
            if (keysHolder is not null)
            {
                foreach (var key in keysHolder.Keys)
                {
                    var handler = r.GetKeyedService<ICommandHandler>(key);
                    if (handler is not null)
                        dispatcher.AddCommand(handler);
                }
            }

            return dispatcher;
        });

        registry.AddSingleton<UpdatePoller>(r =>
        {
            var client = r.GetRequiredService<ITelegramBotClient>();
            var handler = r.GetRequiredService<IUpdateHandler>();
            PollingOptions? options = null;
            if (configurePolling is not null)
            {
                options = new PollingOptions();
                configurePolling(options);
            }
            return new UpdatePoller(client, handler, options);
        });
        return registry;
    }

    public static IServiceRegistry AddTelegramCommand<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] THandler
    >(this IServiceRegistry registry)
        where THandler : class, ICommandHandler, new()
    {
        // Determine the command name without instantiating (use a temporary instance).
        var tempHandler = new THandler();
        var commandKey = tempHandler.Command.TrimStart('/');

        // Register the handler as a keyed singleton using the command name as the key.
        registry.Register(commandKey, typeof(ICommandHandler), typeof(THandler), ServiceLifetime.Singleton);

        // Track the key so AddTelegramPolling can discover all handlers.
        EnsureKeysHolder(registry).Keys.Add(commandKey);

        return registry;
    }

    public static IServiceRegistry AddTelegramCommand(this IServiceRegistry registry, ICommandHandler handler)
    {
        var commandKey = handler.Command.TrimStart('/');

        // Register the instance as a keyed singleton.
        registry.RegisterInstance(commandKey, typeof(ICommandHandler), handler);

        // Track the key so AddTelegramPolling can discover all handlers.
        EnsureKeysHolder(registry).Keys.Add(commandKey);

        return registry;
    }

    private static CommandKeysHolder EnsureKeysHolder(IServiceRegistry registry)
    {
        // CommandKeysHolder is registered as a singleton instance and mutated during registration.
        // This is safe because registration happens at startup before any resolution.
        if (registry is IServiceResolver resolver)
        {
            var existing = resolver.GetService<CommandKeysHolder>();
            if (existing is not null)
                return existing;
        }

        var holder = new CommandKeysHolder();
        registry.RegisterInstance(typeof(CommandKeysHolder), holder);
        return holder;
    }

    /// <summary>
    /// Internal helper that accumulates the command keys registered via
    /// <see cref="AddTelegramCommand{THandler}"/> so <see cref="AddTelegramPolling"/>
    /// can wire them into the <see cref="CommandDispatcher"/>.
    /// </summary>
    internal sealed class CommandKeysHolder
    {
        public List<string> Keys { get; } = [];
    }
}
