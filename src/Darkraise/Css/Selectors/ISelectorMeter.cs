namespace Darkraise.Css.Selectors;

/// <summary>
/// Counts what matching costs, for a caller that bounds it (a script's query): one match can walk every ancestor,
/// sibling and descendant of its element. Either call may throw to end the match.
/// </summary>
internal interface ISelectorMeter
{
    // Nodes about to be visited, or 256 characters about to be compared, each a step.
    void Step(int count);

    // Bytes about to be kept until the query ends.
    void Allocate(long bytes);
}
