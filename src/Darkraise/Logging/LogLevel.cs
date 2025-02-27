namespace Darkraise.Logging;

public enum LogLevel
{
    /// <summary>
    ///     Write log to all registered  writers
    /// </summary>
    All = -1,

    /// <summary>
    ///     Default, no logging
    /// </summary>
    None,

    /// <summary>
    ///     Debugging information, usually needed when troubleshooting
    /// </summary>
    Debug = 1,

    /// <summary>
    ///     Informational logging
    /// </summary>
    Info,

    /// <summary>
    ///     Warn that something didn't went well
    /// </summary>
    Warn,

    /// <summary>
    ///     Used for logging real errors
    /// </summary>
    Error,

    /// <summary>
    ///     Used for unrecoverable problems
    /// </summary>
    Fatal
}
