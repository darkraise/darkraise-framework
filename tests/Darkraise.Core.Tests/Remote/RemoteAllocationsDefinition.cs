namespace Darkraise.Tests.Remote;

// The terminals of SSH, Telnet and raw TCP: a keystroke costs no memory. The counter is that of the whole process, so nothing
// else may run beside these tests. The definition has a file of its own because two parts of CI's native build have such tests,
// and one that lacks it would run them beside the others. By the constant it does not compile then.
[CollectionDefinition(RemoteAllocationsDefinition.Name, DisableParallelization = true)]
public sealed class RemoteAllocationsDefinition
{
    internal const string Name = "RemoteAllocations";
}
