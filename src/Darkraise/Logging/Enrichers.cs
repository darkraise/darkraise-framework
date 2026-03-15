namespace Darkraise.Logging;

/// <summary>
/// Enriches log events with the machine name.
/// </summary>
public sealed class MachineNameEnricher : ILogEnricher
{
    private readonly string _machineName;

    public MachineNameEnricher()
    {
        _machineName = Environment.MachineName;
    }

    public LogEvent Enrich(LogEvent logEvent)
    {
        return logEvent.WithProperty("MachineName", _machineName);
    }
}

/// <summary>
/// Enriches log events with the current thread ID.
/// </summary>
public sealed class ThreadIdEnricher : ILogEnricher
{
    public LogEvent Enrich(LogEvent logEvent)
    {
        return logEvent.WithProperty("ThreadId", Environment.CurrentManagedThreadId);
    }
}

/// <summary>
/// Enriches log events with environment information (application name, environment, version).
/// </summary>
public sealed class EnvironmentEnricher : ILogEnricher
{
    private readonly string? _applicationName;
    private readonly string? _environmentName;
    private readonly string? _version;

    /// <summary>
    /// Creates an environment enricher.
    /// </summary>
    /// <param name="applicationName">The application name to include.</param>
    /// <param name="environmentName">The environment name (e.g., Development, Production).</param>
    /// <param name="version">The application version.</param>
    public EnvironmentEnricher(
        string? applicationName = null,
        string? environmentName = null,
        string? version = null)
    {
        _applicationName = applicationName;
        _environmentName = environmentName;
        _version = version;
    }

    public LogEvent Enrich(LogEvent logEvent)
    {
        var result = logEvent;

        if (!string.IsNullOrEmpty(_applicationName))
        {
            result = result.WithProperty("Application", _applicationName);
        }

        if (!string.IsNullOrEmpty(_environmentName))
        {
            result = result.WithProperty("Environment", _environmentName);
        }

        if (!string.IsNullOrEmpty(_version))
        {
            result = result.WithProperty("Version", _version);
        }

        return result;
    }
}

/// <summary>
/// Enriches log events with the current process ID.
/// </summary>
public sealed class ProcessIdEnricher : ILogEnricher
{
    private readonly int _processId;

    public ProcessIdEnricher()
    {
        _processId = Environment.ProcessId;
    }

    public LogEvent Enrich(LogEvent logEvent)
    {
        return logEvent.WithProperty("ProcessId", _processId);
    }
}
