using Darkraise.Logging;

/// <summary>Ends by an error that nobody catches: nothing in a process itself can show how it ends.</summary>
internal static class CrashMode
{
    /// <summary>What the program returns when the error did not end it.</summary>
    private const int Survived = 3;

    /// <summary>Throws on the main thread, or on another one, with the crash log in <paramref name="folder"/>.</summary>
    public static int Run(string place, string folder)
    {
        CrashLog.Install(folder);
        if (place == "main")
            throw new InvalidOperationException("planted: main");

        new Thread(() => throw new InvalidOperationException("planted: thread")).Start();
        Thread.Sleep(TimeSpan.FromSeconds(30));
        return Survived;
    }
}
