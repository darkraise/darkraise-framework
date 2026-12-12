namespace Darkraise.Testing.Running;

internal static class ReportPaths
{
    public const string Conflict = "the journal, TRX and JUnit reports must use distinct paths";

    public static bool Overlap(string? journal, string? trx, string? junit) =>
        Same(journal, trx) || Same(journal, junit) || Same(trx, junit);

    private static bool Same(string? left, string? right)
    {
        if (left is null || right is null)
            return false;
        try
        {
            return string.Equals(
                Path.GetFullPath(left),
                Path.GetFullPath(right),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
            );
        }
        catch (Exception exception) when (RunWriter.IsWriteFailure(exception))
        {
            // Let the normal read/write path report invalid filenames with the correct exit code.
            return false;
        }
    }
}
