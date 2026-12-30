using Darkraise.Git.Credentials;
using Darkraise.Git.Editing;

// Stands in for a host executable in the askpass and editor tests: the helper checks run before anything else, the
// editor's first, because an editor helper also inherits the askpass variables. The tests of Net start it as the program at
// the other end, and those of CrashLog to crash in it.
if (EditorClient.IsHelperInvocation())
    return EditorClient.Run(args);
if (AskpassClient.IsHelperInvocation())
    return AskpassClient.Run(args);
if (args is ["crash-on-purpose", var place, var folder])
    return CrashMode.Run(place, folder);
if (await PeerModes.RunAsync(args) is { } exitCode)
    return exitCode;

Console.Error.WriteLine(
    "Darkraise.Tests.AskpassHost only runs as an askpass or editor helper, as a peer (mcp, rpc), or to crash."
);
return 2;
