namespace Darkraise.Entities.Tracking;

/// <summary>
/// Represents an entity that tracks who last updated it.
/// </summary>
public interface ITrackUpdatedBy
{
    int? UpdatedBy { get; set; }
}
