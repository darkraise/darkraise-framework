namespace Darkraise.Entities.Tracking;

/// <summary>
/// Represents an entity that tracks when it was created.
/// </summary>
public interface ITrackCreatedTime
{
    DateTimeOffset CreatedOn { get; set; }
}
