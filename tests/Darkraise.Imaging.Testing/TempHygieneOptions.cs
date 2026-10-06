namespace Darkraise.Imaging.Testing;

/// <summary>
/// Whose leftovers <see cref="TempHygiene"/> may collect. A name is owned when it starts with the
/// application name or one of <see cref="ExtraPrefixes"/>, then a hyphen, and ends in a machine-made token.
/// </summary>
public sealed record TempHygieneOptions
{
    public static TempHygieneOptions Default { get; } =
        new()
        {
            Containers = ["darkraise-imaging-test-recovery", "darkraise-imaging-preset-tests", "darkraise-imaging-preset-seed"],
        };

    public string ApplicationName { get; init; } = ImagingProcess.DefaultApplicationName;

    /// <summary>Prefixes owned besides the application name, such as darkfoto's short <c>df</c>.</summary>
    public IReadOnlyList<string> ExtraPrefixes { get; init; } = [];

    /// <summary>Fixed-name parents whose children are judged by their own ages; see <see cref="TempHygiene"/>.</summary>
    public IReadOnlyList<string> Containers { get; init; } = [];

    /// <summary>
    /// The prefix of files a person reads — a transcript or a failure capture — kept for
    /// <see cref="TempHygiene.EvidenceMinimumAge"/> rather than the ordinary age bar. Null: there are none.
    /// </summary>
    public string? EvidencePrefix { get; init; }

    internal IEnumerable<string> OwnedPrefixes => [ApplicationName, .. ExtraPrefixes];
}
