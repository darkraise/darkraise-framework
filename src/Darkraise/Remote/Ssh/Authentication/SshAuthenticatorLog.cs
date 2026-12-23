using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote.Ssh.Authentication;

// What a login logs: each attempt at Debug, with the reason when the server has not judged it, and its success at Information.
// No line holds a word of the server or of a prompt, and none tells anything about a secret.
[Experimental("DRREMOTE001")]
internal static class SshAuthenticatorLog
{
    public static void Attempt(ISimpleLogger? logger, RemoteEndpoint endpoint, SshAuthenticationAttempt attempt)
    {
        if (!RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            return;
        }

        string what = attempt.KeyFingerprint is null ? attempt.Method : $"{attempt.Method} with the key {attempt.KeyFingerprint}";
        string outcome = attempt.Outcome switch
        {
            SshAuthenticationOutcome.NotTried => $"has no verdict. {attempt.WhyNotTried}",
            SshAuthenticationOutcome.Refused => "was refused.",
            SshAuthenticationOutcome.PartiallyAccepted => "was accepted, and the server wants more.",
            _ => "was accepted.",
        };
        RemoteDiagnostics.Log(logger, LogLevel.Debug, $"Login to {endpoint}: {what} {outcome}");
    }

    public static void Authenticated(ISimpleLogger? logger, RemoteEndpoint endpoint, string method)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Information))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Information, $"Logged in to {endpoint} with the method {method}.");
        }
    }
}
