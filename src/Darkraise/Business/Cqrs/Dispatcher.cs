using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// Default dispatcher implementation that resolves handlers from a service resolver.
/// Works with both Darkraise's ServiceContainer and Microsoft DI (via adapter).
/// </summary>
public sealed class Dispatcher : IDispatcher
{
    private readonly IServiceResolver _resolver;
    private readonly ISimpleLogger? _logger;
    private static readonly ConcurrentDictionary<Type, MethodInfo> MethodCache = new();

    /// <summary>
    /// Creates a dispatcher that resolves handlers from <paramref name="resolver"/>.
    /// </summary>
    /// <param name="resolver">The resolver handlers come from.</param>
    /// <param name="logger">The logger for dispatch timings and failures, or <see langword="null"/>.</param>
    public Dispatcher(IServiceResolver resolver, ISimpleLogger? logger = null)
    {
        _resolver = resolver;
        _logger = logger;
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Dispatching resolves the handler type via reflection over the runtime query type, which cannot be statically analyzed for trimming."
    )]
    [RequiresDynamicCode(
        "Dispatching constructs the handler type with MakeGenericType and invokes it via reflection, which requires runtime code generation."
    )]
    public async Task<TResult> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var queryType = query.GetType();
        var handlerType = typeof(IQueryHandler<,>).MakeGenericType(queryType, typeof(TResult));

        _logger?.Debug($"Dispatching query {queryType.Name}");
        var sw = Stopwatch.StartNew();

        var handler = _resolver.GetService(handlerType);
        if (handler is null)
        {
            _logger?.Error($"No handler registered for query type {queryType.Name}");
            throw new InvalidOperationException($"No handler registered for query type {queryType.Name}");
        }

        try
        {
            var method = MethodCache.GetOrAdd(
                handlerType,
                t =>
                    t.GetMethod(nameof(IQueryHandler<IQuery<TResult>, TResult>.Handle))
                    ?? throw new InvalidOperationException(
                        $"Method 'Handle' not found on handler type {t.Name}. Ensure the type correctly implements IQueryHandler."
                    )
            );
            var result = await ((Task<TResult>)method.Invoke(handler, [query, cancellationToken])!);

            sw.Stop();
            _logger?.Debug($"Query {queryType.Name} completed in {sw.ElapsedMilliseconds}ms");

            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            sw.Stop();
            _logger?.Error(
                $"Query {queryType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.InnerException.Message}",
                ex.InnerException
            );
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw; // Unreachable, but satisfies compiler
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"Query {queryType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Dispatching resolves the handler type via reflection over the runtime command type, which cannot be statically analyzed for trimming."
    )]
    [RequiresDynamicCode(
        "Dispatching constructs the handler type with MakeGenericType and invokes it via reflection, which requires runtime code generation."
    )]
    public async Task Execute(ICommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var commandType = command.GetType();
        var handlerType = typeof(ICommandHandler<>).MakeGenericType(commandType);

        _logger?.Debug($"Executing command {commandType.Name}");
        var sw = Stopwatch.StartNew();

        var handler = _resolver.GetService(handlerType);
        if (handler is null)
        {
            _logger?.Error($"No handler registered for command type {commandType.Name}");
            throw new InvalidOperationException($"No handler registered for command type {commandType.Name}");
        }

        try
        {
            var method = MethodCache.GetOrAdd(
                handlerType,
                t =>
                    t.GetMethod(nameof(ICommandHandler<ICommand>.Handle))
                    ?? throw new InvalidOperationException(
                        $"Method 'Handle' not found on handler type {t.Name}. Ensure the type correctly implements ICommandHandler."
                    )
            );
            await (Task)method.Invoke(handler, [command, cancellationToken])!;

            sw.Stop();
            _logger?.Debug($"Command {commandType.Name} completed in {sw.ElapsedMilliseconds}ms");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            sw.Stop();
            _logger?.Error(
                $"Command {commandType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.InnerException.Message}",
                ex.InnerException
            );
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"Command {commandType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    /// <inheritdoc />
    [RequiresUnreferencedCode(
        "Dispatching resolves the handler type via reflection over the runtime command type, which cannot be statically analyzed for trimming."
    )]
    [RequiresDynamicCode(
        "Dispatching constructs the handler type with MakeGenericType and invokes it via reflection, which requires runtime code generation."
    )]
    public async Task<TResult> Execute<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var commandType = command.GetType();
        var handlerType = typeof(ICommandHandler<,>).MakeGenericType(commandType, typeof(TResult));

        _logger?.Debug($"Executing command {commandType.Name}");
        var sw = Stopwatch.StartNew();

        var handler = _resolver.GetService(handlerType);
        if (handler is null)
        {
            _logger?.Error($"No handler registered for command type {commandType.Name}");
            throw new InvalidOperationException($"No handler registered for command type {commandType.Name}");
        }

        try
        {
            var method = MethodCache.GetOrAdd(
                handlerType,
                t =>
                    t.GetMethod(nameof(ICommandHandler<ICommand<TResult>, TResult>.Handle))
                    ?? throw new InvalidOperationException(
                        $"Method 'Handle' not found on handler type {t.Name}. Ensure the type correctly implements ICommandHandler."
                    )
            );
            var result = await ((Task<TResult>)method.Invoke(handler, [command, cancellationToken])!);

            sw.Stop();
            _logger?.Debug($"Command {commandType.Name} completed in {sw.ElapsedMilliseconds}ms");

            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            sw.Stop();
            _logger?.Error(
                $"Command {commandType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.InnerException.Message}",
                ex.InnerException
            );
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw; // Unreachable, but satisfies compiler
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"Command {commandType.Name} failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }
}
