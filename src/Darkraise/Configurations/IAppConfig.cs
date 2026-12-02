namespace Darkraise.Configurations;

public interface IAppConfig
{
    void Save();

    Task SaveAsync();
}

public interface IAppConfig<T> : IAppConfig
    where T : class, new()
{
    T Value { get; }
}
