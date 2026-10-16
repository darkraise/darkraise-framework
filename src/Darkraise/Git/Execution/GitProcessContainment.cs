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
