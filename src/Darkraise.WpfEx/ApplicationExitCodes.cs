namespace Darkraise.WpfEx;

/// <summary>
/// Standard exit codes for Darkraise WPF applications.
/// </summary>
public static class ApplicationExitCodes
{
    /// <summary>Normal application exit.</summary>
    public const int Normal = 0;

    /// <summary>Application exit requested by user.</summary>
    public const int UserRequested = 1;

    /// <summary>Application is restarting.</summary>
    public const int Restart = 2;

    /// <summary>Another instance of the application is already running.</summary>
    public const int SingleInstanceDetected = -1;

    /// <summary>Error with ViewModel configuration.</summary>
    public const int ViewModelError = -2;

    /// <summary>Unhandled exception occurred.</summary>
    public const int UnhandledException = -99;

    /// <summary>Unhandled domain exception occurred.</summary>
    public const int UnhandledDomainException = -98;

    /// <summary>Unhandled dispatcher exception occurred.</summary>
    public const int UnhandledDispatcherException = -97;

    /// <summary>Unhandled task exception occurred.</summary>
    public const int UnhandledTaskException = -96;
}
