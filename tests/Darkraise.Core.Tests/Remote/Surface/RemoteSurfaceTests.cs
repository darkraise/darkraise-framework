using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Remote.Ssh;
using Darkraise.Tests.Remote.Surface.Fixtures;

namespace Darkraise.Tests.Remote.Surface;

// The rules S1 to S11 of the module's public face, which RemoteSurfaceRules names. A native program is trimmed and has not
// every member, so there they return at once: a skip would be another outcome than the JIT's.
public sealed class RemoteSurfaceTests
{
    private const string Root = "Darkraise.Remote";

    private static readonly Assembly Module = typeof(SshConnection).Assembly;

    [Fact]
    public void Faults_OfTheModule_AreNone()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;

        IReadOnlyList<string> faults = RemoteSurfaceRules.Faults(Module, Root);

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    // A scan that finds no type finds no fault either.
    [Fact]
    public void Types_HoldsTheModulesFace()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;

        IReadOnlyList<Type> types = RemoteSurfaceRules.Types(Module, Root);

        Assert.Contains(typeof(SshConnection), types);
        Assert.True(types.Count >= 60, $"Only {types.Count} public types.");
    }

    // Whoever is asked has to see who asks: a callback serves two proxies or a jump host as well.
    [Fact]
    public void Faults_OfAQuestionThatDoesNotSayWhoAsks_AreReported()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;

        IReadOnlyList<string> faults = RemoteSurfaceRules.Faults(
            typeof(RemoteSurfaceTests).Assembly,
            typeof(OpenClass).Namespace!
        );

        Assert.Equal(
            ["S10 Questions.Rename(rename)", "S10 Questions.Replace(replace)", "S10 Questions.Retry(retry)"],
            faults
                .Where(static fault => fault.Contains("without a request", StringComparison.Ordinal))
                .Select(static fault => fault[..(fault.IndexOf(')') + 1)])
        );
    }

    [Fact]
    public void Faults_ReportsWhatBreaksARuleAndNothingElse()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported)
            return;

        IReadOnlyList<string> faults = RemoteSurfaceRules.Faults(
            typeof(RemoteSurfaceTests).Assembly,
            typeof(OpenClass).Namespace!
        );

        Assert.Equal(
            [
                "S1 OpenClass: neither sealed nor static nor abstract",
                "S1 OpenEventArgs: neither sealed nor static nor abstract",
                "S1 OpenException: neither sealed nor static nor abstract",
                "S10 Callbacks.Choose(choose): Func`2 is neither a question nor a notice",
                "S10 Callbacks.Close(closed): Action is neither a question nor a notice",
                "S10 Callbacks.Confirm(confirm): Func`2 is neither a question nor a notice",
                "S10 Callbacks.Copy(progress): progress as Action`1",
                "S10 Callbacks.Filter(filter): Predicate`1 is neither a question nor a notice",
                "S10 Notice: a delegate type",
                "S10 Questions.Rename(rename): a question without a request of the module's own",
                "S10 Questions.Replace(replace): a question without a request of the module's own",
                "S10 Questions.Retry(retry): a question without a request of the module's own",
                "S11 Sftp.FileEntry: starts with none of Sftp, Remote",
                "S11 Ssh.Connection: starts with none of Ssh, HostKey, HostCertificate, KnownHosts",
                "S11 Ssh.IForward: starts with none of Ssh, HostKey, HostCertificate, KnownHosts",
                "S11 Ssh.Keys.PublicKey: starts with none of Ssh, HostKey, HostCertificate, KnownHosts",
                "S11 Ssh.SshJump: a route that does not end in Route",
                "S11 Telnet.Negotiation: starts with none of Telnet, Tcp",
                "S2 Tasks.CountAsync: Async without a task",
                "S2 Tasks.List: a task without Async in the name",
                "S2 Tasks.ReadAsync: a cancellationToken without its default",
                "S2 Tasks.SendAsync: no CancellationToken cancellationToken at the end",
                "S2 Tasks.Wait: a task without Async in the name",
                "S2 Tasks.WriteAsync: no CancellationToken cancellationToken at the end",
                "S3 Secrets.Ask(askPassword): a secret as String",
                "S3 Secrets.ClientSecret: a secret as String",
                "S3 Secrets.Import(privateKey): a secret as Byte[]",
                "S3 Secrets.LogIn(password): a secret as String",
                "S3 Secrets.Unlock(keyPassphrase): a secret as ReadOnlyMemory`1",
                "S4 Secrets.Import(privateKey): has Byte[]",
                "S4 Shapes(sizes): has List`1",
                "S4 Shapes.Add(names): has IEnumerable`1",
                "S4 Shapes.CountAsync: has Int32[]",
                "S4 Shapes.Fill(target): has bytes as Span`1",
                "S4 Shapes.Keys: has IReadOnlyCollection`1",
                "S4 Shapes.Map: has Dictionary`2",
                "S4 Shapes.Tag: has Object",
                "S4 Shapes.TryFind(found): has IList`1",
                "S5 ForeignException: no RemoteException",
                "S5 OpenException: an exception that is not sealed",
                "S5 SilentException: says what happened in its text alone",
                "S6 FixedOptions.Depth: a property of options without get and set",
                "S6 FixedOptions.Name: a property of options without get and set",
                "S6 Report.Depth: can be set after construction",
                "S6 Report.Length: can be set after construction",
                "S7 LinkState: its zero is Open, not Reject, Unknown, Stopped or NotTried",
                "S7 LookupStatus: its zero is missing, not Reject, Unknown, Stopped or NotTried",
                "S8 Exposed.Count: a field",
                "S8 Exposed.Inner: a nested type",
                "S8 Notifier.Changed: an event that is no EventHandler of sealed EventArgs",
                "S8 Notifier.Opened: an event that is no EventHandler of sealed EventArgs",
                "S8 Snapshot.Failed: an event on an object without a life of its own",
                "S9 BothWays: both IDisposable and IAsyncDisposable",
            ],
            faults
        );
    }
}
