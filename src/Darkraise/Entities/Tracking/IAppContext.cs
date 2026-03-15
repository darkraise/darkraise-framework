namespace Darkraise.Entities.Tracking;

/// <summary>
/// Represents the application context for tracking purposes.
/// </summary>
public interface IAppContext
{
    string Name { get; }
    string NodeInstance { get; }
    string BusEndpoint { get; }
    IUserContext UserContext { get; }
}
