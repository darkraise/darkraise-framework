using System.Diagnostics;
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// Default dispatcher implementation that dispatches through a <see cref="CqrsHandlerMap"/> and resolves
/// handlers from a service resolver.
/// Works with both Darkraise's ServiceContainer and Microsoft DI (via adapter).
/// </summary>
public sealed class Dispatcher : IDispatcher
{
    private readonly IServiceResolver _resolver;
    private readonly CqrsHandlerMap _handlers;
    private readonly ISimpleLogger? _logger;

    /// <summary>
    /// Creates a dispatcher that dispatches through <paramref name="handlers"/> and resolves handlers from <paramref name="resolver"/>.
    /// </summary>
    /// <param name="resolver">The resolver handlers come from.</param>
    /// <param name="handlers">The registered handlers.</param>
    /// <param name="logger">The logger for dispatch timings and failures, or <see langword="null"/>.</param>
    public Dispatcher(IServiceResolver resolver, CqrsHandlerMap handlers, ISimpleLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(handlers);
        _resolver = resolver;
        _handlers = handlers;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var queryType = query.GetType();

        _logger?.Debug($"Dispatching query {queryType.Name}");
        var sw = Stopwatch.StartNew();

        if (!_handlers.TryGetQuery<TResult>(queryType, out var invoke))
        {
            var message = $"No handler registered for query type {queryType.Name}; register it with AddQueryHandler";
            _logger?.Error(message);
            throw new InvalidOperationException(message);
        }

        try
        {
            var result = await invoke(_resolver, query, cancellationToken);

            sw.Stop();
            _logger?.Debug($"Query {queryType.Name} completed in {sw.ElapsedMilliseconds}ms");

            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"Query {queryType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task Execute(ICommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var commandType = command.GetType();

        _logger?.Debug($"Executing command {commandType.Name}");
        var sw = Stopwatch.StartNew();

        if (!_handlers.TryGetCommand(commandType, out var invoke))
        {
            var message = $"No handler registered for command type {commandType.Name}; register it with AddCommandHandler";
            _logger?.Error(message);
            throw new InvalidOperationException(message);
        }

        try
        {
            await invoke(_resolver, command, cancellationToken);

            sw.Stop();
            _logger?.Debug($"Command {commandType.Name} completed in {sw.ElapsedMilliseconds}ms");
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"Command {commandType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<TResult> Execute<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var commandType = command.GetType();

        _logger?.Debug($"Executing command {commandType.Name}");
        var sw = Stopwatch.StartNew();

        if (!_handlers.TryGetCommand<TResult>(commandType, out var invoke))
        {
            var message = $"No handler registered for command type {commandType.Name}; register it with AddCommandHandler";
            _logger?.Error(message);
            throw new InvalidOperationException(message);
        }

        try
        {
            var result = await invoke(_resolver, command, cancellationToken);

            sw.Stop();
            _logger?.Debug($"Command {commandType.Name} completed in {sw.ElapsedMilliseconds}ms");

            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"Command {commandType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }
}
