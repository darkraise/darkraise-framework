using System.Diagnostics;

namespace Darkraise.Git.Execution;

// Core holds no native code, so a host that can keep a process tree together (a Windows Job Object, from
// Darkraise.Win32UI) supplies it here; without one the runner still kills by parent id.
public interface IGitProcessContainment
{
    IGitProcessScope Contain(Process process);
}

public interface IGitProcessScope : IDisposable
{
    void Terminate();
}

// A host that can start git already inside its containment implements this beside IGitProcessContainment; the runner
// then never calls Contain for a process it launched, so nothing git starts can run outside the containment. The scope
// a launched process returns must end, in Terminate, every process the launched one started: the runner then never
// walks the process table for it.
public interface IGitProcessLauncher
{
    // Starts the process with every standard stream redirected. Null when the host cannot launch that way; the runner
    // then starts it with Process.Start and calls Contain.
    GitLaunchedProcess? Launch(ProcessStartInfo startInfo);
}

public sealed class GitLaunchedProcess(
    Process process,
    IGitProcessScope scope,
    Stream standardInput,
    Stream standardOutput,
    Stream standardError
)
{
    public Process Process { get; } = process ?? throw new ArgumentNullException(nameof(process));

    public IGitProcessScope Scope { get; } = scope ?? throw new ArgumentNullException(nameof(scope));

    public Stream StandardInput { get; } = standardInput ?? throw new ArgumentNullException(nameof(standardInput));

    public Stream StandardOutput { get; } = standardOutput ?? throw new ArgumentNullException(nameof(standardOutput));

    public Stream StandardError { get; } = standardError ?? throw new ArgumentNullException(nameof(standardError));
}

internal sealed class NoProcessContainment : IGitProcessContainment
{
    internal static readonly NoProcessContainment Instance = new();

    public IGitProcessScope Contain(Process process) => Scope.Instance;

    private sealed class Scope : IGitProcessScope
    {
        internal static readonly Scope Instance = new();

        public void Terminate() { }

        public void Dispose() { }
    }
}
