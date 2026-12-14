using Darkraise.Logging;
using Darkraise.Net;
using Darkraise.Net.Models;

namespace Darkraise.Tests.Net;

public sealed class ProxyServiceTests
{
    [Fact]
    public async Task A_provider_with_only_zero_hosts_fails()
    {
        var name = "zero-hosts-" + Guid.NewGuid().ToString("N");
        ProxyProviderRegistry.Register(new ZeroHostsProvider(name), name);
        try
        {
            var logger = new RecordingLogger();
            using var service = new ProxyService(new AlivePinger(), new RecordingLoggerFactory(logger));

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetNewProxyAsync());

            Assert.Contains($"Provider '{name}' failed: it returned only 0.0.0.0 hosts", logger.Warnings);
        }
        finally
        {
            ProxyProviderRegistry.Unregister(name);
        }
    }

    private sealed class ZeroHostsProvider(string name) : IProxyProvider
    {
        public string Name => name;

        public Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new GetProxiesResult { Proxies = [new ProxyModel { Host = "0.0.0.0", Port = 8080 }] });
    }

    private sealed class AlivePinger : IPinger
    {
        public int Ping(string host, int attempts = 3, int timeout = NetConstants.PingDefaultTimeout) => 1;

        public Task<int> PingAsync(
            string host,
            int attempts = 3,
            int timeout = NetConstants.PingDefaultTimeout,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(1);
    }

    private sealed class RecordingLoggerFactory(RecordingLogger logger) : ISimpleLoggerFactory
    {
        public ISimpleLogger CreateLogger(string categoryName) => logger;

        public ISimpleLogger<T> CreateLogger<T>() => new Typed<T>(logger);

        private sealed class Typed<T>(RecordingLogger inner) : ISimpleLogger<T>
        {
            public string CategoryName => inner.CategoryName;

            public bool IsEnabled(LogLevel level) => true;

            public void Log(LogLevel level, string message, Exception? exception = null) => inner.Log(level, message, exception);

            public void Log(
                LogLevel level,
                string message,
                IReadOnlyList<LogEventProperty> properties,
                Exception? exception = null
            ) => inner.Log(level, message, exception);

            public void Log(LogEvent logEvent) { }
        }
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        private readonly Lock _gate = new();
        private readonly List<string> _warnings = [];

        public IReadOnlyList<string> Warnings
        {
            get
            {
                lock (_gate)
                    return [.. _warnings];
            }
        }

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level != LogLevel.Warning)
                return;
            lock (_gate)
                _warnings.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }
}
