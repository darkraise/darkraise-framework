using Darkraise.Git.Credentials;

// Stands in for a host executable in the askpass tests: the helper check runs before anything else.
if (AskpassClient.IsHelperInvocation())
    return AskpassClient.Run(args);

Console.Error.WriteLine("Darkraise.Tests.AskpassHost only runs as an askpass helper.");
return 2;
