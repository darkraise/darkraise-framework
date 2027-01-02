using Darkraise.Imaging;

namespace Darkraise.IO;

/// <summary>
/// A size, a count, an amount of work or the input itself is over a limit of the caller. The file may be in order; a caller
/// who trusts it can raise the limit.
/// </summary>
/// <param name="message">Which limit was passed.</param>
public sealed class LimitExceededException(string message) : FileFormatException(message);
