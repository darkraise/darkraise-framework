namespace Darkraise.Entities.Tracking;

/// <summary>
/// Represents an entity that tracks who created it.
/// </summary>
public interface ITrackCreatedBy
{
    int CreatedBy { get; set; }
}
