namespace Darkraise.Entities;

/// <summary>
/// Represents an entity that supports soft deletion.
/// </summary>
public interface ISoftDelete
{
    DateTimeOffset? DeletedOn { get; set; }
}
