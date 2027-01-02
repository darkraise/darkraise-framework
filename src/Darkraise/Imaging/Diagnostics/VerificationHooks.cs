using System.Diagnostics;
using System.Globalization;

// Contract: doc 14 §Crash- & fault-injection. Env-gated no-ops when unset; cost when
// disabled is one cached bool branch, so the shipping binary is what gets tested.
namespace Darkraise.Imaging.Diagnostics;

internal static class VerificationHooks
{
    private static string s_prefix = ApplicationPaths.EnvironmentPrefix(ImagingProcess.DefaultApplicationName);
    private static string? s_marksPath;
    private static (string Name, int Nth)? s_crashPoint;
    private static (string Point, string? Scope, int Error, int Nth)? s_fault;
    private static int s_crashHits,
        s_faultHits;
    private static bool s_enabled;
    private static readonly Lock s_gate = new();

    static VerificationHooks() => LoadFrom(key => Environment.GetEnvironmentVariable(key));

    public static void Mark(string name)
    {
        if (!s_enabled || s_marksPath is null)
            return;
        lock (s_gate)
        {
            if (s_marksPath is { } path)
                File.AppendAllText(path, $"{name};{Stopwatch.GetTimestamp()}\n");
        }
    }

    public static void Checkpoint(string name)
    {
        if (!s_enabled || s_crashPoint is not { } cp || cp.Name != name)
            return;
        if (Interlocked.Increment(ref s_crashHits) == cp.Nth)
            Environment.FailFast($"{s_prefix}_CRASHPOINT {name}");
    }

    public static bool FaultPoint(string name, out int error) => FaultPoint(name, null, out error);

    // `scope` is the identity of the WRITER — an engine session, a recovery document — so an armed fault can
    // be narrowed to one of them. The hit counter is process-global, so without this two engines writing on
    // the same channel consume each other's injection: measured as RecoveryStoreTests losing its fault to
    // another engine's autosave timer. A spec with no @scope still matches every writer, which keeps the
    // env-driven crash-injection scripts (doc 14) working unchanged.
    public static bool FaultPoint(string name, string? scope, out int error)
    {
        error = 0;
        if (!s_enabled || s_fault is not { } f || f.Point != name)
            return false;
        if (f.Scope is not null && !string.Equals(f.Scope, scope, StringComparison.Ordinal))
            return false; // armed for a different writer: not our fault, and not our hit to consume
        if (Interlocked.Increment(ref s_faultHits) != f.Nth)
            return false;
        error = f.Error;
        return true;
    }

    internal static void UseApplicationName(string applicationName)
    {
        lock (s_gate)
        {
            s_prefix = ApplicationPaths.EnvironmentPrefix(applicationName);
            s_crashHits = s_faultHits = 0;
            LoadFrom(key => Environment.GetEnvironmentVariable(key));
        }
    }

    internal static void ResetForTests(IDictionary<string, string?> env, string applicationName)
    {
        lock (s_gate)
        {
            s_prefix = ApplicationPaths.EnvironmentPrefix(applicationName);
            ResetForTests(env);
        }
    }

    internal static void ResetForTests(IDictionary<string, string?> env)
    {
        lock (s_gate)
        {
            s_crashHits = s_faultHits = 0;
            LoadFrom(key => env.TryGetValue(key, out var v) ? v : null);
        }
    }

    private static void LoadFrom(Func<string, string?> get)
    {
        s_marksPath = get(s_prefix + "_MARKS");
        s_crashPoint = ParseNamed(get(s_prefix + "_CRASHPOINT"));
        s_fault = ParseFault(get(s_prefix + "_FAULT"));
        s_enabled = s_marksPath is not null || s_crashPoint is not null || s_fault is not null;
    }

    private static (string, int)? ParseNamed(string? spec)
    {
        if (string.IsNullOrEmpty(spec))
            return null;
        var parts = spec.Split(':');
        return (parts[0], parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
    }

    private static (string, string?, int, int)? ParseFault(string? spec)
    {
        if (string.IsNullOrEmpty(spec))
            return null;
        var eq = spec.Split('=', 2); // point[@scope]=error[:nth]
        int at = eq[0].IndexOf('@', StringComparison.Ordinal);
        string point = at < 0 ? eq[0] : eq[0][..at];
        string? scope = at < 0 ? null : eq[0][(at + 1)..];
        var tail = eq[1].Split(':');
        return (
            point,
            scope,
            int.Parse(tail[0], CultureInfo.InvariantCulture),
            tail.Length > 1 ? int.Parse(tail[1], CultureInfo.InvariantCulture) : 1
        );
    }
}
