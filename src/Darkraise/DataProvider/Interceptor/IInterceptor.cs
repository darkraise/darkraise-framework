namespace Darkraise.DataProvider.Interceptor;

/// <summary>
/// Represents an interceptor that can register event handlers.
/// </summary>
public interface IInterceptor
{
    void Register(IDataEvent events);
}
