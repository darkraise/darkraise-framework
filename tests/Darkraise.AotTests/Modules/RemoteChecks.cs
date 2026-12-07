using Darkraise.Remote;

namespace Darkraise.AotTests.Modules;

internal static class RemoteChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Remote", "RemoteEndpoint validates and formats", Endpoint));
        checks.Add(new("Remote", "Exception family keeps its members", Exceptions));
    }

    private static void Endpoint(CheckContext context)
    {
        Rejects(context, "", 22);
        Rejects(context, "example.org", 0);
        Rejects(context, "example.org", 65536);

        foreach (int port in new[] { 1, 65535 })
        {
            RemoteEndpoint accepted = new("example.org", port);
            context.Require(
                accepted.Host == "example.org" && accepted.Port == port,
                $"port {port}: the endpoint holds host {accepted.Host} and port {accepted.Port}"
            );
        }

        string name = new RemoteEndpoint("example.org", 22).ToString();
        context.Require(name == "example.org:22", $"a host name formats as {name}, expected example.org:22");
        string literal = new RemoteEndpoint("::1", 22).ToString();
        context.Require(literal == "[::1]:22", $"an IPv6 literal formats as {literal}, expected [::1]:22");

        RemoteEndpoint first = new("example.org", 22);
        RemoteEndpoint second = new("example.org", 22);
        context.Require(first.Equals(second), $"{first} does not equal {second}");
        context.Require(
            first.GetHashCode() == second.GetHashCode(),
            $"equal endpoints hash to {first.GetHashCode()} and {second.GetHashCode()}"
        );
    }

    private static void Rejects(CheckContext context, string host, int port)
    {
        string accepted = "";
        try
        {
            accepted = new RemoteEndpoint(host, port).ToString();
        }
        catch (ArgumentException) { }

        context.Require(accepted.Length == 0, $"host \"{host}\" with port {port} was accepted as {accepted}");
    }

    private static void Exceptions(CheckContext context)
    {
        RemoteEndpoint endpoint = new("example.org", 22);
        InvalidOperationException inner = new("inner");

        Keeps(context, "RemoteException", new RemoteException("m", true, endpoint, inner), endpoint, inner, true);
        Keeps(context, "RemoteException", new RemoteException("m", false, endpoint, inner), endpoint, inner, false);
        Keeps(context, "connection", new RemoteConnectionException("m", true, endpoint, inner), endpoint, inner, true);
        Keeps(context, "connection", new RemoteConnectionException("m", false, endpoint, inner), endpoint, inner, false);
        Keeps(context, "protocol", new RemoteProtocolException("m", endpoint, inner), endpoint, inner, false);
        Keeps(context, "host key", new RemoteHostKeyException("m", endpoint, inner), endpoint, inner, false);
        Keeps(context, "authentication", new RemoteAuthenticationException("m", endpoint, inner), endpoint, inner, false);
        Keeps(context, "timeout", new RemoteTimeoutException("m", endpoint, inner), endpoint, inner, true);
    }

    private static void Keeps(
        CheckContext context,
        string name,
        Exception exception,
        RemoteEndpoint endpoint,
        Exception inner,
        bool transient
    )
    {
        RemoteException? remote = exception as RemoteException;
        context.Require(remote is not null, $"{name}: the exception is not a RemoteException");
        context.Require(remote!.Message == "m", $"{name}: the message is {remote.Message}");
        context.Require(
            ReferenceEquals(remote.InnerException, inner),
            $"{name}: the inner exception is {remote.InnerException?.Message ?? "null"}"
        );
        context.Require(endpoint.Equals(remote.Endpoint), $"{name}: the endpoint is {remote.Endpoint?.ToString() ?? "null"}");
        context.Require(remote.IsTransient == transient, $"{name}: IsTransient is {remote.IsTransient}, expected {transient}");
    }
}
