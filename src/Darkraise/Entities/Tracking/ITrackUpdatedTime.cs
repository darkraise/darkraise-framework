namespace Darkraise.Entities.Tracking;

/// <summary>
/// Represents an entity that tracks when it was last updated.
/// </summary>
public interface ITrackUpdatedTime
{
    DateTimeOffset? UpdatedOn { get; set; }
}
