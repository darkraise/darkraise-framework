namespace Darkraise;

public interface IBuilder<T>
    where T : class, new()
{
    T Build();
}
