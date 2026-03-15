namespace Darkraise.Entities.Tracking;

/// <summary>
/// Represents an entity that tracks who deleted it (for soft delete).
/// </summary>
public interface ITrackDeletedBy
{
    int? DeletedBy { get; set; }
}
